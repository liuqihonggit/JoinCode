#!/usr/bin/env bash
# ADR 0187 腿 A —— 组件构建 + 打包（CI 与本地共用同一份命令）
#
# 为什么要有这个脚本：这三步的属性必须**逐步完全一致**，而 workflow 里写成内联
# bash 时已经踩过两次「本地验证时我手动传了属性、CI 的脚本漏传」：
#   ① Restore 漏 -p:UsePackedComponents=true → assets 按源码模式锁定，Build 又去编了
#      51 个源码依赖（run 47880042018，111s）；
#   ② Build 漏同一个属性 → Restore 按 packed 只还原 2 个工程，Build 却按源码求值，
#      拉进 Structura / Downloader / Abstractions.Memory，报 NETSDK1004（run 47886079162）。
# 三方属性一致后，restore 的还原面与 build 的求值面才是同一张图。
#
# 用法:
#   bash non_deliverables_tools/scripts/ci-pack-components.sh full
#   bash non_deliverables_tools/scripts/ci-pack-components.sh incremental
#   bash non_deliverables_tools/scripts/ci-pack-components.sh reuse
#   bash non_deliverables_tools/scripts/ci-pack-components.sh incremental --dry-run
#
# incremental 需要 artifacts/ci/compile-set.slnx（由 Resolve-AffectedComponents.py 产出）。
# reuse 是「什么都不做」：判定侧已确认清单、全局输入、Pack 外被引用工程三者与缓存完全一致，
# 也就是缓存里的 nupkg 与 exe 就是这版源码的产物。此时任何编译都是纯浪费（实测 134s）。
set -euo pipefail

MODE="${1:-full}"
DRY_RUN=false
[[ "${2:-}" == "--dry-run" ]] && DRY_RUN=true

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$REPO_ROOT"

COMMON_ARGS=(
  -c Debug --nologo
  -p:SkipLocalPack=true
  -p:JccAnalyzers=false -p:EnableNETAnalyzers=false -p:AnalysisLevel=none
)
PACKED_ARGS=(
  -c Debug --nologo
  -p:JccAnalyzers=false -p:EnableNETAnalyzers=false -p:AnalysisLevel=none
)

run() {
  echo "+ $*"
  $DRY_RUN || "$@"
}

case "$MODE" in
  reuse)
    # 不编、不打包。正确性由判定侧保证：清单覆盖 Pack 工程目录、resources 归属、
    # 全局构建输入、Pack 外被引用工程 —— 四者全一致才可能走到这里。
    # 这个分支的存在意义就是「一次纯文档 / 纯脚本 / 纯测试代码的 PR 不该付 134s 的编译税」。
    echo "reuse: 源码指纹与缓存完全一致，沿用缓存里的组件包与 exe（0 编译）"
    ;;
  incremental)
    SOLN=artifacts/ci/compile-set.slnx
    if [[ ! -f "$SOLN" ]]; then
      echo "::error::缺少 $SOLN —— 先跑 Resolve-AffectedComponents.py（或 mode 判错了）"
      exit 1
    fi
    # packed 模式引用的是 JoinCode.* 组件包，它们只在本目录。nuget.config 在仓库根，
    # 用相对路径，本地与 CI 解析一致。加过就不要重复加（dotnet nuget add source 会报错）。
    if ! grep -q 'key="local-feed"' nuget.config 2>/dev/null; then
      run dotnet nuget add source artifacts/nuget --name local-feed --configfile nuget.config
    fi
    run dotnet restore "$SOLN" --nologo -p:UsePackedComponents=true
    run dotnet build "$SOLN" --no-restore -m "${COMMON_ARGS[@]}" -p:UsePackedComponents=true
    run dotnet pack "$SOLN" --no-build -o artifacts/nuget "${PACKED_ARGS[@]}" -p:UsePackedComponents=true
    ;;
  full)
    SOLN=build/sln/JoinCode.Pack.slnx
    run dotnet restore "$SOLN" --nologo
    run dotnet build "$SOLN" --no-restore -m "${COMMON_ARGS[@]}"
    run dotnet pack "$SOLN" --no-build -o artifacts/nuget "${PACKED_ARGS[@]}"
    ;;
  *)
    echo "::error::未知模式 $MODE（应为 full / incremental / reuse）"
    exit 2
    ;;
esac

if $DRY_RUN; then
  echo "（dry-run：仅打印命令）"
  exit 0
fi

# 增量 / 复用路径最大的风险不是编错而是漏包：少一个 nupkg，下游 restore 就是 NU1101，
# 而它要到十分钟后的测试 job 才炸。当场按数量断言。
if [[ "$MODE" == "incremental" || "$MODE" == "reuse" ]]; then
  count=$(find artifacts/nuget -name '*.nupkg' | wc -l | tr -d ' ')
  echo "artifacts/nuget: $count 个 nupkg（mode=$MODE）"
  if [[ "$count" -lt 120 ]]; then
    echo "::error::组件包只有 $count 个（期望 ≥120）—— $MODE 路径漏包，下游 job 必然 NU1101"
    exit 1
  fi
fi
