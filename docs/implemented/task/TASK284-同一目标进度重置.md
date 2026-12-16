# TASK284 同一目标进度重置（`/goal reset` 与 `GoalOperation.Reset`）

- 状态：已完成（2026-12-16）
- 关联：[ADR 0215](../adr/interaction/0215-state-machine-backtrack-cancel-resume.md)、[TASK283](../../proposed/task/TASK283-交互状态机回退与首步策略修复计划.md)
- 起点：`w3 = decca40b4`（TASK283 第一批已提交；当前无在途 PR，取 TASK284）
- 用户输入：「重置同一目标的进度（回退到第一步：状态回 Pursuing，清空轮数与评估）」

## 1. 语义决策

| 问题 | 决策 | 理由 |
|---|---|---|
| `/goal reset` 是什么 | **同一目标回到第一步**：保留 `GoalId` / `Objective` / `Constraints` / `TokenBudget`，状态回 `Pursuing`，清空轮数、Token、暂停/达成/停滞时间、最近评估与图节点运行态，并以同一目标重启引擎循环 | 用户要的是「重来一遍」，不是「放弃目标」；`clear` 才是放弃（置 `Unmet`） |
| 原 `reset` 别名怎么办 | 从 `clear` 的别名族中移除，`clear` 保留 `stop` / `off` / `cancel` 三个别名 | `reset` 语义与 `clear` 相反，继续当别名会误清目标；别名族与 `/clear` 命令的 `reset` 别名互不影响 |
| 迁移表怎么接 | `GoalOperation` 新增 `Reset`；`GoalStateTransitions.TargetStatus(operation)` 给出唯一目标状态；`Transit(state, operation)` 取代 `Transit(state, target, trigger)`，所有生产迁移只传语义操作 | 调用方不再各自硬编码目标状态（TASK283 B1 的 fail-closed 校验保持）；`Reset` 合法源状态为全部状态（含自环） |
| 重置清哪些字段 | `GoalStateTransitions.ResetProgress`：`TurnsCompleted` / `TokensUsed` / `PausedAt` / `AchievedAt` / `LastEvaluation` / `StagnationAlertedAt`；`ResetGraphProgress`：节点 `AgentId` / `Status` / `Input` / `Output` / `Routes` / `ErrorMessage` / `StartedAt` / `CompletedAt` / `TokensUsed` / `TurnsCompleted` / `LoopIteration` / `NegativeReviewCount` / `NegativeReviewTaskId` | 状态回第一步必须同时清掉「进度证据」，否则状态显示运行中但轮数/评估仍是上一轮 |
| 对话历史怎么办 | 重建为只含目标原文的一条 user 消息 | 回第一步不能让上一轮失败对话污染新循环 |
| 生命周期管线 | `Reset` 复用既有管线：`GoalStateTransitionMiddleware` 调 `ResetProgress`，`GoalEngineControlMiddleware` 置 `ShouldStartEngineLoop`，`GoalHeartbeatControlMiddleware` 置 `ShouldResetHeartbeat`，`GoalStateValidationMiddleware` 要求 `GoalId` 非空 | 不新增旁路；与 Start/Resume 同一条装配链 |

## 2. 实施

- 抽象层：`IGoalEngine.ResetAsync`、`IGoalRegistry.ResetAsync`、`GoalOperation.Reset`（`[EnumValue("reset")]`）；`ResumeLifecycle.Reset` 注释改为「GoalCommand 专属，不是 clear 别名」。
- 状态机：`GoalStateTransitions` 新增 `TargetStatus(GoalOperation)` 与 `ResetProgress(GoalState)`；`Transit` 签名改为 `(GoalState, GoalOperation)`，非法迁移抛 `InvalidOperationException` 且保持原状态。
- 引擎：`GoalEngine.Commands` 新增 `ResetAsync` / `ResetViaPipelineAsync` / `ResetDirectAsync` / `ResetGraphProgress` / `RebuildChatHistoryForReset` / `StartFreshEngineLoop`；`GoalEngine.Runtime` 新增 `ResetCmd` 分派与持久化；所有既有命令（Pause/Resume/Clear/MarkCompleted/MarkUnmet）改传 `GoalOperation`。
- 持久化：`PersistentGoalRegistry.ResetAsync` 委托 `CurrentEngine.ResetAsync`。
- 命令：`/goal reset` 分支（引擎路径先 `RehydrateAsync`，无目标诚实提示；注册表路径先查活跃目标再委托）；同步 `Usage` 与生成物 `modules/tools/cli_nodes/groups/slash/help.txt`。

## 3. 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收（真机/命令输出） |
|---|---|---|---|---|
| 同一目标回到第一步且保留身份与预算 | `GoalStateTransitions.ResetProgress` + `GoalEngine.ResetAsync`（`StartFreshEngineLoop` 不新建 GoalId） | `/goal reset`、`IGoalEngine.ResetAsync`、`IGoalRegistry.ResetAsync` | ✅ | ✅ `GoalStateTransitionsTests.ResetProgress_ShouldReturnToPursuingAndClearProgress_ForEveryStatus`（5 种源状态）；`GoalEngineTests.ResetAsync_AfterClear_Should_ReturnSameGoalToPursuing`（GoalId/Objective 不变、AchievedAt/LastEvaluation 清空、轮数 0） |
| 清空轮数与评估、恢复 Pursuing | `ResetProgress` + `GoalGraphEngine` 重新执行（节点运行态由 `ResetGraphProgress` 清空） | `GoalEnginePipelineTests`、既有状态机测试 | ✅ | ✅ `GoalEnginePipelineTests.ResetAsync_WithPipeline_ClearsProgressAndReturnsToPursuing`（Unmet→Pursuing、LastEvaluation/AchievedAt 为空、Turns/Tokens 为 0）；累计 `Clock.Tests` 553 项通过 |
| `reset` 不再是 `clear` 别名 | `GoalCommand` 独立 `Reset` 分支 + `ResumeLifecycle` 注释 | `/goal reset`、`/goal clear/stop/off/cancel` | ✅ | ✅ `GoalCommandTest.Execute_Reset_ResetsSameGoalInsteadOfClearing`（ResetAsync 1 次、ClearAsync 0 次）、`Execute_Reset_WithoutGoal_ShowsNoGoalMessage`、`Execute_RegistryReset_ResetsViaRegistry`、`Execute_ClearFamily_ClearsGoal`（4 个别名仍 clear）；Composition 定向 52 项通过 |
| 真机 `/goal reset` 可达 | 宿主 slash 调用 → `GoalCommand.ExecuteAsync` | `jcc.exe slash_call /goal` | ✅ | ✅ `jcc.exe slash_call /goal '{"subcommand":"reset"}'` 输出：`当前没有进行中的目标，无法重置（/goal <描述> 启动新目标）`；`jcc-tool-slash.exe goal -h` 帮助已重新生成 |
| 迁移表全量走语义操作 | `GoalStateTransitions.Transit(state, operation)` | `GoalEngine.Commands` 8 处迁移、4 个中间件 | ✅ | ✅ `Transit_ShouldUpdateStatus_WhenTransitionAllowed` / `Transit_ShouldThrowAndKeepStatus_WhenTransitionIllegal`；中间件理论测试新增 Reset 行 |

## 4. 验收记录

- 编译：`dotnet build build/sln/JoinCode.slnx -m:1` → `0 个警告 / 0 个错误`（31.08s）。
- 单测：`dotnet test modules/storage/clock_tests/Clock.Tests.csproj -m:1` → `失败: 0，通过: 553`；`Composition.Tests` 全量 → `失败: 0，通过: 1525`（其中 `GoalCommandTest` 52 项）。
- 真机：`JCC_APP_DATA_FOLDER=.xxx/task284/appdata jcc.exe slash_call /goal '{"subcommand":"reset"}'` → `当前没有进行中的目标，无法重置（/goal <描述> 启动新目标）`（日志 `.xxx/task284/logs/slash_call_reset.txt`）。
- 文档门禁：`Verify-TaskNumbering.py`、`Gen-UserReferenceDocs.py --check` 通过；`generate_slash_cli_node.py` 刷新 `help.txt`。

## 5. 未做项与边界

- **真机「有目标」路径未跑通**：`jcc.exe -p` 在本机挂起（`/help 模型` 同样超时，与本次改动无关），交互式启动目标需要可用 LLM 凭据；该路径由 `GoalEngineTests` / `GoalEnginePipelineTests` / `GoalCommandTest` 覆盖。后续有可用凭据时可用 `/goal <描述>` → `/goal status` → `/goal reset` → `/goal status` 复验。
- **不重置预算字段**：`TokenBudget` / `TurnBudget` 保留（同一目标、同一约束与预算）；不重置 `CreatedAt`。
- **不重建 `mainAgent`**：`StartFreshEngineLoop` 不重走 `RegisterMainAgentAsync`（已有 mainAgent 时它本身也是跳过），复用原注册。
- **不清理磁盘产物**：`ResetGraphProgress` 只清内存节点运行态，不删除工作区文件或历史任务记录。
- `reset` 从 `clear` 别名族移除属于行为变更，已在 `ResumeLifecycle` 与 `GoalCommand` 的 Usage/Enum 注释同步。
