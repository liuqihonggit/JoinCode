# TASK301 — CI 第二段缺口评估（main 合并后二次验证）

> 状态：implemented · 日期：2026-12-18 · 实施：2026-12-19 · 触发方式调整：2026-12-19 · 关联：ADR 0026（PR 两段式流水线）

## 1. 结论先行

ADR 0026 承诺「第二段：main 合并后自动触发自身 CI 实现二次验证」，但**实际配置没有兑现**：主 `ci.yml` 只在 `pull_request: [main]` 触发，push 到 main 不触发任何完整 CI。这是真实的架构欠账，不是推测。

修复不是加一行 `push:` 就能完成——存在两个硬性技术障碍，且改动会触及分支保护（PR #860 有惨痛教训：workflow job 变了但 required checks 没同步，CI 全绿却无法合并）。

**最终形态**：`.github/workflows/ci-daily-main-verify.yml`，每日 UTC 04:00 定时 + `workflow_dispatch` 手动触发，复用 ci.yml 的 5 个 `workflow_call` 子工作流做全量验证。**不是每次合并触发**——逐次全量的机时成本远超收益。

## 2. 证据

### 2.1 ADR 承诺
`docs/implemented/adr/interaction/0026-pr-two-stage-pipeline.md`：
- 背景：「PR 上 CI 通过后合并到 main，但 squash 合并后哈希变化，导致 main 实际编译失败」的盲区。
- 决策第 2 条：「**第二段（main → main CI）**：main 合并后自动触发自身 CI 实现二次验证」。

### 2.2 实际配置（评估时）
- `.github/workflows/ci.yml`：`on: pull_request: branches: [main]`，无 push 触发。
- `.github/workflows/ci-cache-warm.yml` 注释自认：「`ci.yml` 只在 pull_request 上触发，默认分支从来不跑 CI」，并专门做缓存预热补偿。
- 分支保护 required checks = 30 个 context（2026-12-18 实测），与 workflow job 名一一对应。
- 现状替代：PR CI（29 pass）+ `ci-nightly-build.yml`（每日 03:00 UTC，只 build+pack 且缓存命中时跳过、不跑测试）+ 若干专项日跑（uncovered / flaky / command-test / GUI / AOT），都非"合并后立即"且覆盖不等价。

### 2.3 可复用资产
`ci.yml` 的实质 job 已是 `workflow_call` 子工作流：
- `ci-build.yml`、`ci-unit-tests.yml`、`ci-integration.yml`、`ci-e2e.yml`、`ci-architecture.yml`（均 `on: workflow_call`）。
因此新建"定时触发"的编排层可直接复用，无需复制 job 定义。

## 3. 两个技术障碍（为什么不能直接加 push）

1. **PR-context 表达式在 push/schedule 事件为空**：`ci.yml` 的 `task-doc-gate`、`detect` job 大量使用 `github.event.pull_request.base.sha` / `head.sha`。push/schedule 下它们是空字符串，`git diff "$BASE" "$HEAD"` 会失败。→ 新编排层必须排除这两个 PR 专属 job。
2. **分支保护 required checks 语义**：新 workflow 的 check name 与 PR 的不同（评估时的假设）。PR #860 曾因 job 改名未同步 38 个 context 导致合并被卡。

> **实施期更正（2026-12-19）**：上条"新 workflow 的 check name 与 PR 不同"是**错误假设**。GitHub 对 reusable workflow 的 check name 规则是 `caller job id / called job name`——只要新编排层沿用 ci.yml 的 5 个 job id（`build` / `architecture` / `unit-tests` / `integration` / `e2e`），check name 就与现有 30 个 required contexts **天然重合**，无需改分支保护。且 squash 合并后 main 上的 commit 是**新 SHA**，PR CI 的 checks 挂在旧 SHA 上，两者互不污染。因此"影子运行"的正确含义是：**沿用同名 check、但不把 main 的 run 当作任何 PR 的合并门禁**（main 的 schedule/push 本就不受 PR 保护规则拦截），失败只在 Actions 面板可见。这比"新名字 + 手动加白名单"少一次高风险的保护配置写入。

## 4. 实施方案（当前形态）

新建 `.github/workflows/ci-daily-main-verify.yml`：
- 触发：`on: schedule: cron '0 4 * * *'`（每日 UTC 04:00 = 北京 12:00，紧随 `ci-nightly-build.yml` 的 03:00）+ `workflow_dispatch`（便于按需复验，与 `ci-cache-warm.yml` 同模式）。
- 内容：编排 `workflow_call` 复用 ci-build / ci-architecture / ci-unit-tests / ci-integration / ci-e2e；**不含** task-doc-gate / detect（PR 专属，依赖 PR context）。
- 依赖形状与 `ci.yml` 完全一致：`build` 先行，`architecture` 并行，`unit-tests` / `integration` / `e2e` 挂在 `build` 之后。check name 天然对齐 30 个 required contexts，也避免 build 失败时白跑测试。
- 门禁策略：**沿用同名 check，但不改分支保护配置**（见 §3 实施期更正）。schedule run 不受 PR 保护规则拦截，失败只在 Actions 面板可见。
- 机时：每天一轮全量 CI，不是每次合并一轮。

## 5. 决策结论（项目负责人授权自主拍板，2026-12-19）

| 决策点 | 初始结论 | 最终结论（同日调整） |
|--------|----------|----------------------|
| 1. 机时成本 | 接受"每次合并跑全量" | **改为每日一次**：项目 PR 频率高（一天可数十次），逐次全量成本远超收益；每日一次仍覆盖当天所有合并的新 SHA |
| 2. 是否进 required checks | 不改保护配置 | 不改（check name 天然重合，§3 更正；规避 PR #860 重演） |
| 3. `ci-cache-warm.yml` | 保留 | 保留；注释随触发方式更新，不再提及 post-merge |
| 4. 是否更新 ADR 0026 | 更新 | 更新；决策正文不变，补实现落点与触发方式变更记录 |

## 6. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 每日定时的全量验证编排层 | `.github/workflows/ci-daily-main-verify.yml` | 是 | 是：run `50489304456`，`event=workflow_dispatch`，`head_sha=7475c3f19`，`conclusion=success`（见 §7.2） |
| 每次合并不再触发全量 CI | 新 workflow 无 `push` 触发 | 是 | 是：合并 `7475c3f19` 后 push run 只有 `CI Cache Warm`（因改了该文件），无 `CI Post-Merge`（见 §7.3） |
| 5 个 `workflow_call` 复用、排除 PR 专属 job | 同上 jobs 段 | 是 | 是：沿用初版已真机验证的 job 定义（28 job：27 success + 1 skipped），无 detect / task-doc-gate |
| check name 与 30 个 required contexts 对齐 | caller job id 沿用 ci.yml | 是 | 是：28 个 job name ⊆ 30 required contexts，差集恰为 `detect` / `task-doc-gate`；**无需改分支保护** |
| ADR 0026 / cache-warm 注释说真话 | `0026-pr-two-stage-pipeline.md` / `ci-cache-warm.yml` | 是 | 是：文档与配置已同步 |

## 7. 真机验收记录（真实输出）

### 7.1 初版 push 触发（历史证据，已撤销）

PR #1100 于 2026-12-19 20:09 squash 合并为 `d7aad39c0`，main 产生 push，自动触发 `CI Post-Merge`：

```text
$ jcc gh api repos/liuqihonggit/JoinCode/actions/workflows/ci-post-merge.yml/runs --jq ...
total_count= 1
50485583958 in_progress None push d7aad39c03 2026-12-19T12:09:38Z

$ jcc gh run watch 50485583958 --compact --interval 30
Run 50485583958 已完成: success

$ jcc gh api .../actions/runs/50485583958/jobs | python 汇总
=== jobs: 28
=== check runs: 30
Counter({'success': 29, 'skipped': 1})

$ 集合核对
required contexts: 30
post-merge jobs  : 28
job ⊆ required  : True | job - required = []
required - job   : ['detect', 'task-doc-gate']
```

第二次合并同样触发 run `50486624640`，结论 `success`——证明"每次合并都触发"成立，也正是**要降频的原因**。

### 7.2 当前每日版（手动触发验证编排）

```text
$ jcc gh api -X POST repos/liuqihonggit/JoinCode/actions/workflows/ci-daily-main-verify.yml/dispatches -f ref=main
（HTTP 204，无输出）

$ jcc gh api .../actions/workflows/ci-daily-main-verify.yml/runs
total_count: 1
50489304456 queued None workflow_dispatch 7475c3f19de7 2026-12-19T12:48:28Z

$ 后台守候（第 18 次查询）
{"status":"completed","conclusion":"success"}

$ jcc gh api .../actions/runs/50489304456/jobs | python 汇总
jobs: 28 Counter({'success': 27, 'skipped': 1})
  build / Build                    success
  architecture / gate              success
  architecture / Contract Compile  skipped
  ...（其余 25 个均 success）
```

**覆盖路径**：
- 成功：5 个 `workflow_call` 编排、28 job（27 success + 1 skipped）、check name 沿用 ci.yml job id。
- 边界：`architecture / Contract Compile (all implementers)` 依赖链跳过（非失败），与 PR CI 行为一致。
- 未验证：① cron 自动触发的实际时点（需等到次日 UTC 04:00；语法已由 GitHub 接受且 workflow 未被禁用）；② 失败时的通知渠道（首期只 Actions 面板可见，无外部通知）。

### 7.3 合并后不再触发全量 CI（核心诉求）

PR #1103 合并为 `7475c3f19` 后查询 push 事件 run：

```text
$ jcc gh api 'repos/.../actions/runs?event=push&per_page=15'
最近 push runs: 1
  CI Cache Warm    7475c3f19de7  2026-12-19T12:47:25Z  <== 本次合并
本次合并 commit 上的 push run: ['CI Cache Warm']
其中有 CI Post-Merge 吗: False
```

`CI Cache Warm` 是因本次改了 `ci-cache-warm.yml` 而按窄路径触发，与 post-merge 无关。**「不能每次合并就来一次」的诉求已由真机验证成立。**

## 8. 触发方式变更记录（2026-12-19）

用户反馈："PR 合并之后 main 总是跑了一次 CI……我 PR 速度很多次……如果可以每天一次就可以验证很多东西"。

- **旧**：`ci-post-merge.yml`，`on: push: [main]` —— 每次合并触发全量，一天可数十次。
- **新**：`ci-daily-main-verify.yml`，`on: schedule: '0 4 * * *'` —— 每天一次。
- **处理**：旧文件归档到 `.xxx/archived-workflows/ci-post-merge.yml.20261219-2041.del`（AGENTS.md 铁律：禁止删除，走归档），不留在工作流目录避免重复触发。
- **保留**：初版真机证据（§7.1）不删除——它证明了编排层本身可行，也解释了为什么要降频。

## 9. 未做（本批边界）

- 未修改分支保护配置（check name 天然重合，无需写保护名单）。
- 未改任何 `workflow_call` 子工作流内容（复用既有资产，零行为变更）。
- 未把失败接入通知渠道（首期只在 Actions 面板可见；如需企业微信/邮件通知另起批次）。
- 未改动 `ci-nightly-build.yml`（职责不同：它负责组件包缓存与 pack，本工作流负责全量回归）。
