# TASK301 — CI 第二段缺口评估（main 合并后二次验证）

> 状态：proposed · 日期：2026-12-18 · 关联：ADR 0026（PR 两段式流水线）· 需项目负责人决策后实施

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

## 4. 推荐方案（待决策）

新建 `.github/workflows/ci-post-merge.yml`：
- 触发：`on: push: branches: [main]`（squash 合并产生 push）。
- 内容：编排 `workflow_call` 复用 ci-build / ci-unit-tests / ci-integration / ci-e2e / ci-architecture；**不含** task-doc-gate / detect（PR 专属）。
- 门禁策略：**首期不加入分支保护 required checks**，只在 Actions 面板可见 + 失败时通知。运行稳定 N 次后再评估是否纳入。
- 机时：每次合并多跑一轮全量 CI（ADR 0026 已接受"CI 运行两次、耗时增加"的负面后果）。

## 5. 需项目负责人拍板的决策点

1. 是否接受"每次 push 到 main 多跑一轮全量 CI"的机时成本？
2. 首期新 check 是否纳入 required checks？（建议：否，先影子运行）
3. `ci-cache-warm.yml` 是否保留？（若补了 post-merge CI，它的缓存预热价值下降但不冲突，建议保留）
4. 是否同步更新 ADR 0026 的"第二段"描述为实际实现？

## 6. 未做（本批边界）

本批未修改任何 workflow 文件、未改分支保护、未改 ADR。理由：改 CI 门禁是外部可见的高风险动作，且决策点需项目负责人确认。所有事实已固化为本文档，确认后可按 §4 实施。
