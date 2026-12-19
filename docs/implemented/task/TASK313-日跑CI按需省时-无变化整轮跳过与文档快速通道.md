# TASK313 日跑 CI 按需省时：无变化整轮跳过与文档快速通道

> 状态：implemented · 日期：2026-12-19 · 关联：ADR 0026 / TASK301 / FIX012

## 1. 背景与诉求

TASK301 把 ADR 0026 的"第二段"从逐次 push 降频为每日一次（`.github/workflows/ci-daily-main-verify.yml`，`schedule 0 4 * * *` + `workflow_dispatch`）。降频解决了"每次合并白跑一轮"，但每日这一轮仍然**无条件跑满 5 个全量 job**。

项目负责人反馈："只要能省就省；每天跑的话，如果和前一天没有任何区别，是不是也应该直接跳过不跑？"

这里有两个不同层次的"省"，必须分开设计：

| 层次 | 判定 | 收益 | 对应机制 |
|------|------|------|----------|
| 省步骤 | 基线 → 当前 SHA 之间**只有文档改动** | 5 个 job 照常运行（保 check 名），内部重步骤跳过 | FIX012 的 `docs_only` 输入 |
| 省整轮 | 基线 → 当前 SHA **完全相同**（无新提交） | 5 个 job 全部跳过，整轮约 10 秒 | 新增 `detect` 闸门 + job 级 `if` |

**关键事实**：GitHub Actions 原生没有"schedule 无变化就跳过"的设计。`paths` / `paths-ignore` 只对 push / pull_request 生效，schedule 事件不带 diff；`concurrency` 只防重复 run，不防无意义 run。必须自己算基线。

## 2. 基线选取（核心设计）

日跑不能照搬 PR 的 `detect`：PR 有 `github.event.pull_request.base.sha` / `head.sha`，schedule 下两者皆空。

基线按优先级取：

1. **上一次成功 run 的 `head_sha`**：查本 workflow 的 `actions/runs?status=success`，取最新一条。
   - 只取成功的：若上一轮失败，基线仍是更早的成功点，当前 SHA 会被算进 diff → 重新验证，不会"上次红了这次同 SHA 却跳过"。
   - 手动 `workflow_dispatch` 也算基线来源（它同样是一次真实验证）。
2. **24 小时前的最新 commit**：`git rev-list -1 --before="24 hours ago" HEAD`。
   - 用于 Actions run 历史被清理 / API 不可达时降级。这个环境下曾实测 `total_count=2`，历史 run 被大幅清理，仅靠 API 会导致每轮都降级全量。
3. **全量兜底**：基线为空、基线 commit 不在本地浅克隆中 → 直接判 `changed=true` + `non-docs=true`，宁可多跑不可漏验。

`workflow_dispatch` 增加 `force` 布尔输入：`force=true` 时跳过基线比对，强制全量（人工要求复验时的逃生口）。

## 3. 实现要点

### 3.1 `detect` job（新增）

- `permissions: contents: read, actions: read`（查 run 历史必须有 `actions: read`）。
- `actions/checkout@v5` 带 `fetch-depth: 0`（基线 commit 必须在本地）。
- 输出：`changed` / `non-docs` / `architecture-docs` / `contract`，语义与 ci.yml 的 detect 一致。
- 文件过滤继续显式 `-c core.quotePath=false`（FIX012 的坑，中文文档名不能被转义）。
- API 调用失败用 `curl -fsSL` 的非零退出码捕获，**不 `set -e` 直接失败**，而是打 warning 后走 24h 回退。

### 3.2 5 个 job 的接法

- `needs: detect`。
- **省整轮**：每个 job 加 `if: needs.detect.outputs.changed == 'true'`。
  - 与 PR 不同：schedule run 不受 PR 分支保护拦截，job 级 `if` 造成的 check 名退化（PR #1107 的坑）在这里**不构成风险**。
- **省步骤**：沿用 FIX012 的 `with: docs_only`，不能直接照搬 `non-docs != 'true'` 还要兼顾 `architecture-docs` / `contract`。

## 4. 决策与取舍

- **不改分支保护**：日跑 check 只作 Actions 面板信号，不进 required contexts（沿用 TASK301 决策）。
- **不撤销日跑**：`ci-nightly-build.yml` 只 build+pack 且缓存命中时跳过、不跑测试；撤销等于让 ADR 0026 继续欠账。
- **失败不跳过**：基线只取成功 run；上一轮失败时当前 SHA 仍在 diff 内，会被重新验证。
- **API 不可达不跳过**：降级到 24h 基线；再不行就全量。

## 5. 验收

### 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|------|----------|--------|--------|--------|
| 无新提交时整轮跳过 | `detect` 的 `changed` 输出 + 5 job 的 `if` | `ci-daily-main-verify.yml` | 是 | 是：run `50495055768`，detect success + 5 job skipped |
| 纯文档改动时省掉编译 | `docs_only` 输入 | 5 个 `workflow_call` | 是 | 是：run `50495377162`，detect 判定纯文档；build 11 个真实步骤全 skipped，整轮 30 秒 |
| API 历史缺失时降级而非跳过 | 24h 基线 + 全量兜底 | `detect` 步骤 | 是 | 是：run `50494292684` 历史为空 → 降级 24h 基线 → 全量 29 job success |
| 强制全量逃生口 | `workflow_dispatch.inputs.force` | `detect` 步骤 | 是 | 是：run `50495170176` detect 日志 `FORCE: true` → `🔒 force=true，强制全量验证`（后续 job 主动取消省机时） |
| 检查名与 required contexts 不变 | job id 沿用 | 分支保护 | 是 | 是：run `50494292684` 29 job 均为 `build / Build` 形式，全部 success |

### 5.1 真机证据：run A（首次 dispatch，无历史基线）

```text
POST .../actions/workflows/ci-daily-main-verify.yml/dispatches  {ref: main}
run 50494292684  event=workflow_dispatch  head_sha=32ab13f9b8df  conclusion=success
detect 日志：
  ℹ️ 基线降级为 24h 前 commit 6c63c1b3a1db
  📋 基线 6c63c1b3a1db → 当前 32ab13f9b8df：有代码改动，跑全量 CI
jobs: 29 个，全部 success（含 detect + 5 个复用编排下的全部子 job）
```

### 5.2 真机证据：run B（同 SHA 第二次 dispatch，整轮跳过）

```text
run 50495055768  event=workflow_dispatch  head_sha=32ab13f9b8df  conclusion=success
detect 日志：
  ⏭ 与上次成功验证同 SHA（32ab13f9b8df），整轮跳过
jobs: 6 个 —— detect=success，build / architecture / unit-tests / integration / e2e 全部 skipped
耗时约 10 秒（对比 run A 约 8 分钟）
```

**为什么 skipped 不影响正确性**：run B 的基线来自 run A 的成功记录（API 查到），SHA 完全相同意味着 main 自上次成功验证后没有任何提交——A 已覆盖当前代码，无需重跑。

### 5.3 真机证据：run C（force 逃生口）

```text
POST .../dispatches  {ref: main, inputs: {force: true}}
run 50495170176  head_sha=32ab13f9b8df
detect 日志：FORCE: true → 🔒 force=true，强制全量验证
build / Build 已进入 in_progress；为节省机时在该点主动 cancel（conclusion=cancelled，不作为基线）
```

**取消副作用说明**：基线只取 `status=success` 的 run，cancelled run 不会被选为基线；下一次正常 dispatch 仍以 run B 为基线。

### 5.4 真机证据：run D（纯文档 diff 的省步骤路径）

把 §5.1~§5.3 的证据写回本文件（纯 `.md` 改动）后 dispatch：

```text
run 50495377162  event=workflow_dispatch  head_sha=729c0fb9be7d  conclusion=success
detect 日志：
  📄 基线 32ab13f9b8df → 当前 729c0fb9be7d：纯文档改动，跳过内部重步骤
jobs: 29 个，28 success + 1 skipped（Contract Compile 依赖链跳过）
build / Build 的 13 个步骤中仅 Set up job / Complete job 为 success，
  其余 11 个（Checkout / Setup .NET SDK / Cache / Resolve affected / Build and pack /
  Assert / Upload 等）全部 skipped —— check 名与 success 结论保留，编译真的没跑。
created_at 13:52:06Z → updated_at 13:52:36Z：整轮约 30 秒（对比 run A 约 8 分钟）
```

### 5.5 四轮对照

| run | 场景 | 判定 | 5 个 job | 耗时 |
|-----|------|------|----------|------|
| `50494292684` | 首次 dispatch，无历史基线 | 降级 24h 基线 → 代码改动 | 全量，29 job success | ~8 分钟 |
| `50495055768` | 同 SHA 第二次 dispatch | 同 SHA → 整轮跳过 | 5 个全部 skipped | ~10 秒 |
| `50495170176` | `force=true` | 强制全量 | 已进 build 后主动取消 | — |
| `50495377162` | 纯文档 diff | 纯文档 → 省步骤 | 照常 success，内部 11 步 skipped | ~30 秒 |

**结论**：两层"省"都成立且与正确性不冲突——同 SHA 跳过是因为上次成功记录已覆盖当前代码；纯文档跳过内部步骤但 check 名完整，不挡任何闸门。

## 6. 未做（本批边界）

- 不把 `docs_only` 机制推广到 `ci-gui-daily.yml` / `daily-command-test.yml` / `mutation-testing.yml`——它们的目标不同（GUI 冒烟、命令测试、变异测试），改动面需单独评估。
- 不把日跑 check 纳入 required checks（沿用 TASK301 影子语义）。
- cron 自动触发的实际时点需等到次日 UTC 04:00 才能观察；语法已由 GitHub 接受。
