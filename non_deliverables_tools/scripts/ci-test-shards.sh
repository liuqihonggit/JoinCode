#!/usr/bin/env bash
# CI 测试分片执行器 —— 把「一个 job 里串行跑 N 个项目/测试类」改成「N 路并发」。
#
# 为什么需要它：GitHub 的 ubuntu runner 有 4 个核，而 dotnet test 每个进程只用 1 个
# 测试宿主跑一个程序集（xUnit 内并行只在多 Collection 时生效，本仓 E2E 是单 Collection）。
# 于是多测试类的 job 里大部分核在空转 —— 实测 E2E - Tools 343s 中 249s 是串行等待。
#
# 四种模式：
#   build  <parallelism> <proj...>            并行 dotnet build（仅用于「项目之间无共享依赖」的场景；
#                                             测试工程普遍共享契约层，并发 build 会撞 deps.json 文件锁，
#                                             CI 单测已改为在 workflow 里串行 build + 本脚本只并发 test）
#   proj   <parallelism> <proj...>            并行跑各项目自己的测试（一个进程一个项目）
#   class  <parallelism> <proj> <class...>    并行跑同一程序集内各测试类（一个进程一个类）
#   auto   <parallelism> <proj>               自动发现测试类，按用例数贪心分桶后并行跑
#                                             （新增测试类不需要改 CI 过滤器）
#
# 统一行为：
#   * 最多 <parallelism> 个并发（CI 里传核数）；
#   * 测试分片失败 → 自动重跑（FLaky 自证），退避重试仍失败才整体退出非 0（真红不掩盖）；
#   * build 模式不重试（编译失败不会是偶发，且重试浪费机时）；
#   * 每个分片写自己的 trx，文件名含分片键，互不覆盖。
#
# 为什么有重试（2026-12-06）：PR #882 的 CI 出现 Host.Tests 1/1490 偶发失败，
# 本地 1494 全绿无法复现，重跑 job 后通过。4 路并发下慢机的资源竞争是常见根因。
# 2027-01 纵深防御：单次立即重跑无法穿透持续数秒的并发窗口 → 默认最多 3 次重试
# （总 4 次尝试），第 1/2/3 次重试前分别退避 5s/15s/30s（SHARD_RETRY_MAX /
# SHARD_RETRY_DELAYS 可覆盖，SHARD_RETRY=0 仍可全局关闭），每次尝试保留独立日志。
# 关键约束：不能让重试掩盖真失败 —— 所以 (1) 重跑只针对失败分片、(2) 每次失败的
# 测试名+错误+栈帧必须保留输出、(3) 重跑通过标记 [FLAKY] 警告而非静默吞掉。
set -uo pipefail

mode="${1:?usage: ci-test-shards.sh <build|proj|class> <parallelism> [args...]}"
parallelism="${2:?missing parallelism}"
shift 2

if ! [[ "$parallelism" =~ ^[0-9]+$ ]] || [ "$parallelism" -lt 1 ]; then
  echo "[shards] invalid parallelism: $parallelism" >&2
  exit 2
fi

BUILD_ARGS="-c Debug --nologo -p:UsePackedComponents=true -p:JccAnalyzers=false -p:EnableNETAnalyzers=false -p:AnalysisLevel=none"
TEST_FILTER="Category!=Integration&Category!=Benchmark&Category!=Flaky"
RETRY_ENABLED="${SHARD_RETRY:-1}"
RETRY_MAX="${SHARD_RETRY_MAX:-3}"
if ! [[ "$RETRY_MAX" =~ ^[0-9]+$ ]]; then RETRY_MAX=3; fi
read -r -a RETRY_DELAYS <<<"${SHARD_RETRY_DELAYS:-5 15 30}"
shard_dir="$(mktemp -d)"
shard_index=0
shard_keys=()

# 起一个后台分片：日志先进各自的文件，结束后再整体吐出，避免多进程输出交错成乱码。
# 命令本身也落盘，供失败重跑复用（bash 数组无法跨函数可靠传递，用 NUL 分隔文件存）。
spawn_shard() {
  local key="$1"; shift
  local log="$shard_dir/${shard_index}.log"
  local rc="$shard_dir/${shard_index}.rc"
  local cmd="$shard_dir/${shard_index}.cmd"
  shard_index=$((shard_index + 1))

  printf '%s\0' "$@" >"$cmd"
  (
    "$@" >"$log" 2>&1
    echo $? >"$rc"
  ) &
  shard_keys+=("$key|$log|$rc|$cmd")
}

# 串行重跑一个分片：读取 cmd 文件还原 argv，日志/退出码写到带尝试序号的 .retryN.* 旁车文件，
# 保留每次重试现场（不覆盖首次失败证据，也便于区分第几次通过/失败）。
rerun_shard() {
  local log="$1" cmd="$2" attempt="$3"
  local rlog="${log%.log}.retry${attempt}.log"
  local rrc="${log%.log}.retry${attempt}.rc"
  mapfile -d '' -t argv <"$cmd"
  "${argv[@]}" >"$rlog" 2>&1
  echo $? >"$rrc"
}

# 从 dotnet test 日志里提取 xunit 失败证据（测试名 + 错误 + 栈帧）。
# 目标是让 flaky 通过时仍留下"第一次到底哪条红了"的可审计痕迹，
# 而不是一句"重跑通过"把证据抹掉（CI log 是唯一的现场）。
extract_failure_evidence() {
  local log="$1"
  awk '
    /^  Failed / || /^\[xUnit.net.*\[FAIL\]/ { print; wantErr = 1; next }
    wantErr && /Error Message:/ { print; wantErr = 2; next }
    wantErr == 2 && /Stack Trace:/ { print; wantErr = 3; next }
    wantErr == 3 && /^  [A-Za-z_]/ { print; wantErr = 0; next }
    wantErr == 2 && /^     / { print; next }
    wantErr == 3 && /^  / { print; next }
    /^Test Run Failed\./ || /^     Failed:/ { print }
  ' "$log" | head -60
}

# 并发窗口：活跃子进程数到顶就等一个先退出。
throttle() {
  while [ "$(jobs -rp | wc -l)" -ge "$parallelism" ]; do
    wait -n || true
  done
}

case "$mode" in
  build)
    for proj in "$@"; do
      throttle
      echo "=== Building: $proj ==="
      # shellcheck disable=SC2086
      spawn_shard "$proj" dotnet build "$proj" $BUILD_ARGS
    done
    ;;
  proj)
    for proj in "$@"; do
      name="$(basename "$proj" .csproj)"
      throttle
      echo "=== Testing: $proj ==="
      # shellcheck disable=SC2086
      spawn_shard "$proj" dotnet test "$proj" $BUILD_ARGS --no-build \
        --filter "$TEST_FILTER" \
        --logger "console;verbosity=normal" \
        --logger "trx;LogFileName=${name}.trx"
    done
    ;;
  class)
    proj="${1:?missing csproj for class mode}"
    shift
    for cls in "$@"; do
      throttle
      echo "=== Testing class: $cls ==="
      # shellcheck disable=SC2086
      spawn_shard "$cls" dotnet test "$proj" $BUILD_ARGS --no-build \
        --filter "FullyQualifiedName~${cls}" \
        --logger "console;verbosity=normal" \
        --logger "trx;LogFileName=${cls}.trx"
    done
    ;;
  auto)
    proj="${1:?missing csproj for auto mode}"
    # 发现测试类：dotnet test --list-tests 输出缩进的 FQN（方法级），类名 = 去掉最后一段。
    # 用 build 保证程序集存在（--list-tests 需要已编译产物）。
    # shellcheck disable=SC2086
    dotnet build "$proj" $BUILD_ARGS >/dev/null || exit 1
    # shellcheck disable=SC2086
    list="$(dotnet test "$proj" $BUILD_ARGS --no-build --list-tests 2>/dev/null \
      | grep -E '^[[:space:]]+[A-Za-z_][A-Za-z0-9_.]*\.[A-Za-z0-9_]+$' || true)"

    if [ -z "$list" ]; then
      echo "[shards] no tests discovered in $proj" >&2
      exit 1
    fi

    # 贪心分桶：按类的用例数从多到少，依次放进当前最空的桶 —— 各桶墙钟尽量接近。
    buckets="$(printf '%s\n' "$list" | awk -v n="$parallelism" '
      {
        fqn = $1
        cls = fqn
        sub(/\.[^.]+$/, "", cls)
        cnt[cls]++
        if (!(cls in seen)) { seen[cls] = 1; order[++k] = cls }
      }
      END {
        # 插入排序（类数量在千级以内，够用且不依赖 gawk 扩展）
        for (i = 2; i <= k; i++) {
          key = order[i]; keyCnt = cnt[key]; j = i - 1
          while (j >= 1 && cnt[order[j]] < keyCnt) { order[j + 1] = order[j]; j-- }
          order[j + 1] = key
        }
        for (i = 1; i <= n; i++) load[i] = 0
        for (i = 1; i <= k; i++) {
          best = 1
          for (b = 2; b <= n; b++) if (load[b] < load[best]) best = b
          bucket[best] = bucket[best] "|" order[i]
          load[best] += cnt[order[i]]
        }
        for (b = 1; b <= n; b++) if (bucket[b] != "") print b "\t" substr(bucket[b], 2)
      }')"

    while IFS=$'\t' read -r idx classes; do
      [ -n "${classes:-}" ] || continue
      filter="$(printf '%s' "$classes" | sed 's/|/|FullyQualifiedName~/g; s/^/FullyQualifiedName~/')"
      throttle
      echo "=== Testing bucket $idx ($(printf '%s' "$classes" | tr -cd '|' | wc -c | tr -d ' ')+1 classes) ==="
      # shellcheck disable=SC2086
      spawn_shard "bucket$idx" dotnet test "$proj" $BUILD_ARGS --no-build \
        --filter "$filter" \
        --logger "console;verbosity=normal" \
        --logger "trx;LogFileName=bucket${idx}.trx"
    done <<<"$buckets"
    ;;
  *)
    echo "[shards] unknown mode: $mode" >&2
    exit 2
    ;;
esac

wait	# 收尾：等所有分片跑完
failures=0
failed_keys=()
flaky_keys=()
for entry in "${shard_keys[@]:-}"; do
  [ -n "$entry" ] || continue
  key="${entry%%|*}"
  rest="${entry#*|}"
  log="${rest%%|*}"
  rest="${rest#*|}"
  rc="${rest%%|*}"
  cmd="${rest#*|}"
  code="$(cat "$rc" 2>/dev/null || echo 1)"
  # 过滤器写错类名时 dotnet test 退出码仍是 0（只打印 "No test matches ..."）——
  # 那会让一个拼错的类名静默跳过整组用例、CI 依然绿。按失败处理，且不重试（确定性错误）。
  if [ "$code" -eq 0 ] && grep -qE "No test matches the given testcase filter|没有与给定测试用例筛选器匹配" "$log"; then
    echo "--- [FAIL:no-tests] $key"
    tail -20 "$log"
    failures=$((failures + 1))
    failed_keys+=("$key")
    continue
  fi
  if [ "$code" -eq 0 ]; then
    echo "--- [OK] $key"
    # 通过的分片默认不吐日志（trx 已上传）；要排查可疑的绿，置 SHARD_VERBOSE=1。
    [ "${SHARD_VERBOSE:-0}" = "1" ] && cat "$log"
    continue
  fi

  # 失败分片：先保留证据，再决定是否重跑。
  echo "--- [FAIL:$code] $key (first attempt)"
  extract_failure_evidence "$log"
  tail -40 "$log"

  # build 模式不重试（编译错误确定性）；SHARD_RETRY=0 可全局关闭。
  if [ "$mode" = "build" ] || [ "$RETRY_ENABLED" != "1" ]; then
    failures=$((failures + 1))
    failed_keys+=("$key")
    continue
  fi

  retry_succeeded=0
  last_code="$code"
  last_log="$log"
  delay_count="${#RETRY_DELAYS[@]}"
  for ((attempt = 1; attempt <= RETRY_MAX; attempt++)); do
    retry_delay=0
    if [ "$delay_count" -gt 0 ]; then
      delay_index=$((attempt - 1))
      if [ "$delay_index" -ge "$delay_count" ]; then delay_index=$((delay_count - 1)); fi
      retry_delay="${RETRY_DELAYS[$delay_index]}"
      if ! [[ "$retry_delay" =~ ^[0-9]+$ ]]; then retry_delay=0; fi
    fi
    echo "--- [RETRY $attempt/$RETRY_MAX] $key 第 $((attempt + 1)) 次尝试（退避 ${retry_delay}s；历史失败证据已保留如上）"
    if [ "$retry_delay" -gt 0 ]; then sleep "$retry_delay"; fi
    rerun_shard "$log" "$cmd" "$attempt"
    retry_code="$(cat "${log%.log}.retry${attempt}.rc" 2>/dev/null || echo 1)"
    if [ "$retry_code" -eq 0 ]; then
      # 重跑通过 = 偶发。警告但不红，同时把证据留在 CI 日志（首次失败输出已在上面）。
      echo "--- [FLAKY] $key 第 $((attempt + 1)) 次尝试通过（退避重试命中；疑似环境偶发/资源竞争）；建议治理该测试"
      flaky_keys+=("$key")
      retry_succeeded=1
      break
    fi
    last_code="$retry_code"
    last_log="${log%.log}.retry${attempt}.log"
    echo "--- [FAIL:$retry_code] $key 第 $((attempt + 1)) 次尝试仍失败"
    extract_failure_evidence "$last_log"
  done
  if [ "$retry_succeeded" -eq 0 ]; then
    echo "--- [FAIL:$last_code] $key 共 $((RETRY_MAX + 1)) 次尝试全部失败（已耗尽退避重试，判定为真红）"
    extract_failure_evidence "$last_log"
    tail -40 "$last_log"
    failures=$((failures + 1))
    failed_keys+=("$key")
  fi
done

if [ "${#flaky_keys[@]}" -gt 0 ]; then
  echo "[shards] ⚠️ flaky shard(s) (retried OK, evidence above): ${flaky_keys[*]}" >&2
fi
rm -rf "$shard_dir"

if [ "$failures" -ne 0 ]; then
  echo "[shards] $failures shard(s) failed: ${failed_keys[*]}" >&2
  exit 1
fi
flaky_suffix=""
if [ "${#flaky_keys[@]}" -gt 0 ]; then
  flaky_suffix=", flaky=${#flaky_keys[@]}"
fi
echo "[shards] all shards passed (mode=$mode, parallelism=$parallelism$flaky_suffix)"
