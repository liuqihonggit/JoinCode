# 0261. 审查闭环收敛：审核发现账本、审核鱼群工作流与主机阶段门禁

> 根因：代码审查由主代理在自身上下文里单发自审，缺少跨轮发现账本与收尾门禁，导致同一类缺陷跨轮重复膨胀、自由文本 subject 换名即可绕过计数、返工后无人复审也能自验通过；用户一句「审核这个 PR」与 `/review` 两条入口各自为政，无法保证必然派审、必然复审、必然收敛。
> 触发条件：改动 `RoundGateSession` / `RoundGatePolicy` / `RoundGatePrompts` / `RoundGateToolHandlers` / `ReviewFindingLedger` / `ReviewWorkflowSession` / `ReviewSchoolSpec` / `QueryEngine` 审核观测与收尾门禁 / `ReviewCommand` / `SecurityReviewCommand` / `review_workflow` 提示段 / `ReviewConvergence` 开关与 `ReviewWorkflowSession.*` 参数时适用。
> 有效期：2027-12-29（复审前有效；到期按 ADR 0241 第四十一条复审续期）

- 状态：accepted（2026-12-29）
- 日期：2026-12-29
- 决策者：项目负责人
- 关联：[ADR 0241](0241-jcca-project-style-regulation.md)（第十三条开关分级、第十九条纵深防御、第四十三条要求分层）、[ADR 0164](0164-round-gate-state-machine.md)（轮次闸门状态机）、[ADR 0243](0243-governance-elasticity-and-binary-verification.md)（二值验收）、[TASK380](../../../proposed/task/TASK380-审查闭环收敛护栏落地.md)

## 决策

1. **审核发现账本按「类」跨轮记账**（`ReviewFindingLedger`）：`defect_class` 形如 `类:severity,类:severity`，严重度 `blocker`/`major`/`nit`；`finding_origin` 区分 `introduced`（默认，计轮数与熔断）与 `pre_existing`（首轮前存量，单列留档不阻塞通过）；`Fixed` 类重报重新打开并记 `FindingRepeats`，`Settled`（用户验收/降级后）不再重开；nit 入账但不阻塞 clean round。
2. **收敛计数与熔断挂在同一 `RoundGateSession`**：`ReviewConvergence` 开启时 `3 自验 fail` 计失败轮（`MaxReviewRounds=3`），`8 返工` 必填 `defect_class`、同类返工 > `MaxDefectReworks=2` 或同一返工项下一轮冒出新类达到 `MaxChurn=1` 即熔断，全部强制 `7 重新规划`；`8 返工` 不再重置自验失败连击。`3 verdict=pass` 必须经过本轮已完成的审核鱼群、无未关闭 blocker/major，且连续 `CleanRoundsToConverge=2` 个 clean round 才收敛（`5 完成` 要求 `Converged` 或 `Stopped`）。
3. **对外统一「金鱼 / 鱼群」，底层复用 `SwarmFormation`**：鱼群 = 1 个审核 swarm（`swarm_spawn` 单次提交），金鱼 = 其中 1 个只读 `variant="verification"` 节点；`ReviewerMode` 两档 `ThreeFish`（默认：`code` = `correctness`/`contract`/`tests`，`security` = `authz`/`input`/`secrets`）与 `OneFish`（1 节点 `goldfish` 合并三维度），只差条数，走同一门禁与同一汇总规则；不新增 `fish_*` 工具。`SwarmFormation` 关闭或 shadow 时降级为单条 `agent(subagent_type="verification")`（日志 `reviewer=single-fallback`），否则 `shadow=true` 与不合规节点集合均被拒绝受理；命令在降级环境下向用户打印提示。`round_gate` 的 `sources` 参数把来源金鱼 id 真正接入账本 `Sources`。
4. **单入口 `/review [pr] [--fish 3|1]` 与 `/security-review [--fish 3|1]`**：工作流开启时作为唯一入口启动会话级审核工作流（`ReviewWorkflowRegistry`）并发送种子提示；裸 `/review` 交互式先选范围再追加一问选择成本档位（3 条金鱼默认 / 1 条金鱼省成本）；自然语言「审核这个 PR」「一条金鱼/三条金鱼」由 `review_workflow` 提示段关键词触发并按文本识别档位启动同一工作流。
5. **主机阶段门禁而非提示词自觉**：`QueryEngine` 在循环起始与工具结果处理时同步工作流（`swarm_spawn` 校验受理、写文件标记需复审、回抛按节点状态聚合、`agent(verification)` 识别单条降级、`swarm_delete` 终止工作流），阶段未完成时 `EvaluateStop` 拦截收尾并给出下一步；派审受理后仅在 `AwaitingReviewResults` 且待回抛期间允许结束本轮，回抛后必须 `round_gate(3, ..., sources=...)` 汇总才能继续；有金鱼失败且节点全部终态进入 `AwaitingReplace`，不得借待回抛逃逸，必须 `swarm_control(replace)` 补齐；失败后未写文件不得空转派新鱼群；复审必须新 `swarm_id` + 新金鱼。工作流账本、失败轮/clean/churn 计数、返工标记与类返工次数挂在 `ReviewWorkflowSession` 上跨回调查询持久化，避免异步回抛新起 `RoundGateSession` 时状态归零。
6. **纵深防御与开关分级**：仅 2 个开关 — 总开关 `ReviewConvergence`（`JCC_REVIEW_CONVERGENCE`，默认 true）+ 子开关 `ReviewConvergenceWorkflow`（`JCC_REVIEW_CONVERGENCE_WORKFLOW`，默认 true）；总关时回退旧闸门与旧 `/review` 行为，总开子关时保留护栏但不强制派审工作流。阈值 `ReviewWorkflowSession.MaxReviewRounds` / `MaxChurn` / `CleanRoundsToConverge` 落在 `params-abstractions.yaml`，不得硬编码。

## 替代方案（不采纳）

| 方案 | 放弃原因 |
|---|---|
| 主代理在自身上下文里自审 + 提示词劝告 | 同上下文自审有确认偏误，且无账本/门禁时换名 subject 即可绕过熔断，无法防止整夜循环 |
| 照搬 EGM 多命令插件（`/egm-*` 一串入口） | 开发者要记多套命令与流程；只在主代理侧保留一个 `/review` 入口并可选成本档位，交互更轻 |
| 新增独立 `fish_*` 工具与鱼群服务 | 与现有 `SwarmFormation`（`swarm_spawn` / `swarm_control` / replace / shadow / 异步回抛）重复建设；统一名称复用即可 |
| 以单条 `agent` 代替三节点鱼群 | 单条 agent 要么 fork 继承主代理上下文（非零上下文），要么只读一个维度；并行不同维度审核与可替换金鱼由鱼群机制承载 |
| 在工作流内另写一套终验判定 | 违反 ADR 0164「唯一裁决点仍是 RoundGateSession」，会出现两套结论不一致 |

## 验证

- 单元测试：`ReviewFindingLedgerTests` / `ReviewSchoolSpecTests` / `ReviewWorkflowSessionTests` / `ReviewConvergenceSessionTests` / `RoundGateSessionTests` / `RoundGatePolicyTests` / `RoundGateToolHandlersTests` / `QueryEngineRoundGateTests`，覆盖按类计数、存量分流、nit 不挡 clean、Settled 不重开、churn 与失败轮熔断跨查询保持、8 缺 `defect_class` 报错、3 pass 需已完成鱼群与连续 clean、`5 完成` 需 Converged、节点集合校验与 shadow 拒绝、失败金鱼 AwaitingReplace 与 replace 映射、未修不得空转复审、`sources` 入账、工作流激活时强制收尾门禁。
- 真机二值验收（ADR 0243）：同一输入在 `JCC_REVIEW_CONVERGENCE=off` 与 `on` 下各跑一次并留存原样输出与差异，记录于 TASK380 四列验收表。
- 静态门禁：`Verify-FeatureFlagCatalog.py`、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py` 与 `Build-AllDomains.ps1` 全通过。