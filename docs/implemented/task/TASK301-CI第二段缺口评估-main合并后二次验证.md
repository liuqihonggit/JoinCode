# TASK301 — CI 第二段缺口评估（main 合并后二次验证）

> 状态：implemented · 日期：2026-12-18 · 实施：2026-12-19 · 关联：ADR 0026（PR 两段式流水线）

## 1. 结论先行

ADR 0026 承诺「第二段：main 合并后自动触发自身 CI 实现二次验证」，但**实际配置没有兑现**：主 `ci.yml` 只在 `pull_request: [main]` 触发，push 到 main 不触发任何完整 CI。这是真实的架构欠账，不是推测。

但**修复不是加一行 `push:` 就能完成**——存在两个硬性技术障碍，且改动会触及分支保护（PR #860 有惨痛教训：workflow job 变了但 required checks 没同步，CI 全绿却无法合并）。因此本批只做评估与方案，实施前需明确决策。

## 2. 证据

### 2.1 ADR 承诺
`docs/implemented/adr/interaction/0026-pr-two-stage-pipeline.md`：
- 背景：「PR 上 CI 通过后合并到 main，但 squash 合并后哈希变化，导致 main 实际编译失败」的盲区。
- 决策第 2 条：「**第二段（main → main CI）**：main 合并后自动触发自身 CI 实现二次验证」。

### 2.2 实际配置
- `.github/workflows/ci.yml`：`on: pull_request: branches: [main]`，无 push 触发。
- `.github/workflows/ci-cache-warm.yml` 注释自认：「`ci.yml` 只在 pull_request 上触发，默认分支从来不跑 CI」，并专门做缓存预热补偿。
- 分支保护 required checks = 30 个 context（2026-12-18 实测），与 workflow job 名一一对应。
- 现状替代：PR CI（29 pass）+ `ci-nightly-build.yml`（schedule）承担了部分二次验证，但 nightly 是定时、非"合并后立即"，且覆盖不等价。

### 2.3 可复用资产
`ci.yml` 的实质 job 已是 `workflow_call` 子工作流：
- `ci-build.yml`、`ci-unit-tests.yml`、`ci-integration.yml`、`ci-e2e.yml`、`ci-architecture.yml`（均 `on: workflow_call`）。
因此新建"push 触发"的编排层可直接复用，无需复制 job 定义。

## 3. 两个技术障碍（为什么不能直接加 push）

1. **PR-context 表达式在 push 事件为空**：`ci.yml` 的 `task-doc-gate`、`detect` job 大量使用 `github.event.pull_request.base.sha` / `head.sha`。push 事件下它们是空字符串，`git diff "$BASE" "$HEAD"` 会失败。→ 新编排层必须排除这两个 PR 专属 job。
2. **分支保护 required checks 语义**：新 workflow 的 check name 与 PR 的不同。若直接加入 required checks，会改变所有 PR 的合并门禁（新 check 在未触发的 PR 上显示 pending，堵死 auto-merge）。PR #860 曾因 job 改名未同步 38 个 context 导致合并被卡。→ 新 check 应先作为"影子信号"，不进 required checks，观察稳定后再决策是否纳入。

> **实施期更正（2026-12-19）**：上条"新 workflow 的 check name 与 PR 不同"是**错误假设**。GitHub 对 reusable workflow 的 check name 规则是 `caller job id / called job name`——只要新编排层沿用 ci.yml 的 5 个 job id（`build` / `architecture` / `unit-tests` / `integration` / `e2e`），check name 就与现有 30 个 required contexts **天然重合**，无需改分支保护。且 squash 合并后 main 上的 commit 是**新 SHA**，PR CI 的 checks 挂在旧 SHA 上，两者互不污染。因此"影子运行"的正确含义是：**沿用同名 check、但不把 main 的 run 当作任何 PR 的合并门禁**（main push 本就不受 PR 保护规则拦截），失败只在 Actions 面板可见 + 通知。这比"新名字 + 手动加白名单"少一次高风险的保护配置写入。

## 4. 实施方案（已落地）

新建 `.github/workflows/ci-post-merge.yml`：
- 触发：`on: push: branches: [main]`（squash 合并产生 push）+ `workflow_dispatch`（便于按需复验，与 `ci-cache-warm.yml` 同模式）。
- 内容：编排 `workflow_call` 复用 ci-build / ci-unit-tests / ci-integration / ci-e2e / ci-architecture；**不含** task-doc-gate / detect（PR 专属，依赖 PR context）。
- 依赖形状与 `ci.yml` 完全一致：`build` 先行，`architecture` 并行，`unit-tests` / `integration` / `e2e` 挂在 `build` 之后。这样 check name 天然对齐 30 个 required contexts，也避免 build 失败时白跑测试。
- 门禁策略：**沿用同名 check，但不改分支保护配置**（见 §3 实施期更正）。main push 不受 PR 保护规则拦截，失败只在 Actions 面板可见 + 通知。
- 机时：每次合并多跑一轮全量 CI（ADR 0026 已接受"CI 运行两次、耗时增加"的负面后果）。

## 5. 决策结论（项目负责人授权自主拍板，2026-12-19）

| 决策点 | 结论 | 依据 |
|--------|------|------|
| 1. 机时成本 | **接受** | ADR 0026 已承诺且已列负面后果；#1098 引入 `version.props` 单一版本源后，squash 合并的哈希漂移风险更真实，二次验证不是奢侈 |
| 2. 是否进 required checks | **不改保护配置** | check name 天然重合（§3 更正）；省一次高风险的保护名单写入，规避 PR #860 重演 |
| 3. `ci-cache-warm.yml` | **保留** | 与 post-merge CI 写的缓存不冲突；其窄路径触发在 post-merge 未跑时可兜底；但修正其过时注释 |
| 4. 是否更新 ADR 0026 | **更新** | 决策不变，补"实现落点 + 影子语义"，让 accepted ADR 与现实一致；不改决策正文 |

## 6. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| push main 触发的编排层 | `.github/workflows/ci-post-merge.yml` | 是 | 待合并后真机 run 补记 |
| 5 个 `workflow_call` 复用、排除 PR 专属 job | 同上 jobs 段 | 是 | 待合并后真机 run 补记 |
| check name 与 30 个 required contexts 对齐 | caller job id 沿用 ci.yml | 是 | 待合并后 Actions 面板补记 |
| ADR 0026 与 cache-warm 注释说真话 | `0026-pr-two-stage-pipeline.md` / `ci-cache-warm.yml` | 是 | 是：文档与配置已同步 |

## 7. 未做（本批边界）

- 未修改分支保护配置（决策 2：check name 天然重合，无需写保护名单）。
- 未改任何 `workflow_call` 子工作流内容（复用既有资产，零行为变更）。
- 未把 post-merge 的失败接入通知渠道（首期只在 Actions 面板可见；如需企业微信/邮件通知另起批次）。
