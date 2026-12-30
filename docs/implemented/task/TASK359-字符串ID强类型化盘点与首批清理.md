# TASK359 字符串 ID 强类型化（盘点 + 首批清理）

- 状态：进行中
- 日期：2026-12-24
- 范围：全仓 `modules/**/*.cs`（盘点）；`modules/abstractions/abstractions_primitives_shared/ids`、`modules/abstractions/agents`、`modules/llm/agents_coordinator_backend`、`modules/llm/agents_team`、`test/unit/abs.core.tests`（首批清理）

## 目标

消除跨方法、跨接口、跨 DTO 以裸字符串传递 ID 的写法：ID 参数/属性/字段/返回值一律改为强类型（结构体或类），由类型区分「会话 ID 」「目标 ID」「面板 ID」，编译期拦住错传；JSON 等对外格式保持裸字符串不变，由转换器负责编解码。

## 盘点（基线）

扫描规则：`\bstring\??\s+(@?[A-Za-z_][A-Za-z0-9_]*Id)\b`（`modules/**/*.cs`，排除 obj/bin）。数值型（`long` / `int`）与同名既有类型另行登记。

- 字符串型 ID：**361 种**（大小写归一后）、**4453 处声明**、**22711 处标识符引用**、覆盖 **137 个 csproj**。
- 分布：50+ 处声明 15 种；10–49 处 48 种；5–9 处 41 种；2–4 处 98 种；1 处 159 种（长尾多为局部变量/单点参数）。
- 既有强类型 ID 先例：`ObjectId`（实体）、`JsonRpcId`（JSON-RPC）、`PrId` / `RunId` / `WorkflowId` 等 20 个 gh API 数值型 readonly record struct（命名空间 `McpToolDispatch`，声明在 `modules/tools/gh/api/*Id.cs`）；后续批次遇到同名类型复用而不是新建同名类型。

Top 30（decls=声明数，files=含声明的文件数，uses=标识符引用数，modules=主要域:声明数）：

| ID | decls | files | uses | modules |
|---|---:|---:|---:|---|
| sessionid | 774 | 563 | 3818 | cognition:195, services:174, abstractions:173 |
| agentid | 561 | 356 | 2852 | llm:256, abstractions:195, cognition:66 |
| taskid | 253 | 158 | 1359 | cognition:69, abstractions:65, storage:62 |
| teamid | 187 | 82 | 769 | llm:101, abstractions:44, storage:41 |
| nodeid | 166 | 117 | 570 | composition:51, apps:26, llm:24 |
| modelid | 162 | 170 | 741 | abstractions:75, apps:18, guard:17 |
| clientid | 112 | 61 | 526 | mcp:63, services:24, abstractions:18 |
| requestid | 94 | 89 | 504 | abstractions:33, services:22, apps:13 |
| tooluseid | 89 | 74 | 286 | abstractions:28, guard:19, cognition:11 |
| runid | 83 | 33 | 411 | tools:83（gh 已有数值型 `RunId`） |
| toolid | 78 | 43 | 305 | abstractions:38, tools:28, generators:10 |
| consumerid | 60 | 78 | 323 | composition:39, abstractions:11, guard:4 |
| teammateid | 57 | 33 | 256 | storage:35, abstractions:12, llm:10 |
| environmentid | 52 | 49 | 244 | services:50, abstractions:2 |
| toolcallid | 51 | 59 | 232 | cognition:26, abstractions:12, apps:9 |
| ruleid | 44 | 51 | 277 | guard:14, abstractions:12, llm:9 |
| sandboxid | 40 | 18 | 151 | guard:28, abstractions:9, cognition:3 |
| groupid | 39 | 37 | 186 | abstractions:31, cognition:7, apps:1 |
| queryid | 39 | 31 | 237 | apps:17, cognition:13, storage:5 |
| goalid | 35 | 43 | 201 | storage:17, abstractions:15, llm:3 |
| workflowid | 33 | 22 | 134 | storage:31（gh 已有数值型 `WorkflowId`） |
| executionid | 32 | 10 | 142 | guard:15, abstractions:9, llm:6 |
| buildid | 29 | 17 | 237 | cognition:22, abstractions:6, composition:1 |
| forkid | 29 | 16 | 176 | llm:24, abstractions:5 |
| chunkid | 29 | 17 | 143 | perception:24, abstractions:5 |
| spanid | 27 | 26 | 106 | abstractions:15, mcp:6, cognition:5 |
| analyzerid | 26 | 119 | 219 | generators:26（分析器常量标识） |
| jobid | 25 | 29 | 198 | tools:24, cognition:1 |
| sceneid | 25 | 18 | 95 | cognition:18, abstractions:6, tools:1 |
| messageid | 24 | 39 | 187 | llm:14, abstractions:6, guard:4 |
| paneid | 22 | 6 | 90 | llm:17, abstractions:5 |

原始清单（仅本机临时扫描产物，不入库）：`.xxx/id-scan/string-id-inventory.json`（全量 361 种）、`.xxx/id-scan/string-id-occurrences.tsv`（逐处声明）。

数值型（`long` / `int`）另见约 120 处声明（如 `jobId` 31 处、`runId` 20 处、`processId` 26 处，均在 gh API、MCP 请求注册、进程管理等边界）；UUID 型多为 `Guid.NewGuid().ToString()` 生成后以字符串形态保存的 ID（`RequestId`、`MessageId`、`EventId`、`BridgeId` 等）。

## 剩余盘点（2026-12-30）

已落地 39 个强类型 ID（`ids/*Id.cs`）。按同一扫描口径（`\bstring\??\s+(@?[A-Za-z_][A-Za-z0-9_]*Id)\b`，`modules/**/*.cs`，排除 `obj`/`bin`）复核当前代码：

- 剩余 **264 种 / 1323 处声明 / 584 个文件**。
- 分布：50+ 处 5 种；10–49 处 18 种；5–9 处 34 种；2–4 处 74 种；1 处 133 种。
- Top 10：`modelId` 160、`toolId` 88、`runId` 82、`consumerId` 60、`nodeId` 56、`groupId` 48、`ruleId` 44、`analyzerId` 26、`jobId` 25、`languageId` 18。

| 档 | 规模 | 说明 | 处置 |
|---|---:|---|---|
| 名称型 | ≈600 处 | `modelId` / `toolId` / `consumerId` / `groupId` / `ruleId` / `analyzerId` / `languageId` / `partId` / `policyId` / `userId` / `eventId` / `*ModelId` 等为配置名、常量名或与日志类型冲突（约定第 8 条） | 保留 string，不建类型 |
| 已强类型 ID 残留 | ≈240 处 | `runId` / `nodeId` / `jobId` / `senderId` / `repoId` / `planId` / `agentId` / `swarmId` / `sessionId` 等多为 gh 私有代码、DTO/协议边界、局部变量；少数真实漏网（`AotHandlerRegistryBuilder.AddHandler`、`SwarmDagValidator` 的 `nodeId`） | 逐处判定：边界保留 string，核心路径补收敛 |
| 未建类型候选 | ≈300–350 处 | `planId` / `senderId` / `projectId` / `claimId` / `experimentId` / `cellId` / `foldId` / `edgeId` / `sourceId` / `monitorId` / `archiveId` / `elicitationId` / `parentId` / `childId` 等，多为 ≤4 处声明的小批量 | 按批新建类型并迁移 |
| 长尾（仅 1 处声明） | 133 种 | 局部变量或私有参数居多 | 先判语义，再定建类型或保留 |

工作量约为已完成部分的 1/3–1/2，约 3–5 个批次（每批 1–2 个类型族，均需全仓编译 + 受影响测试 + 每类型 4 条 `TypedIdJsonContractTests`）。

## 约定（强类型 ID 样式）

1. **数值型**（long/int）→ `readonly record struct XxxId { long Value }`，构造校验正数；既有 `modules/tools/gh/api/*Id.cs` 为准。
2. **UUID 型** → `sealed record class XxxId`，封装 `Guid Value`；空白/`Guid.Empty` 为非法。
3. **字符串型** → `readonly record struct XxxId`，封装 `string Value`；null 与空串归一化为空标识（`IsEmpty`），与 `default` 等值；提供 `From(string?)` / `Parse(string)` / `TryParse(string?, out XxxId)`。
4. **不提供 string ↔ ID 隐式转换**：只允许显式 `From`/`Parse`/`Value`/`ToString()`，防止裸字符串继续穿透签名。
5. **落点**：契约层 `modules/abstractions/abstractions_primitives_shared/ids/XxxId.cs`，命名空间 `JoinCode.Abstractions.Ids`（该工程被 118/137 个声明项目可达；未全局导入的项目在 `GlobalUsings.cs` 增加 `global using JoinCode.Abstractions.Ids;`）。
6. **JSON 线上格式不变**：每个 ID 自带 `[JsonConverter(typeof(XxxIdJsonConverter))]`，序列化为裸字符串；`null` 反序列化为空标识；非字符串 token 抛 `JsonException`；AOT 源码生成上下文（`JsonSerializerContext`）直接支持。
7. **同名冲突**：已有同名既有类型（`RunId` / `WorkflowId` / `PrId` / `RepoId` / `IssueId` / `LabelId` / `ReleaseId` / `RunJobId` / `RunArtifactId` / `SshKeyId` / `GpgKeyId` / `CacheId` / `AutolinkId` / `RulesetId` / `DeployKeyId` / `ReleaseAssetId`）时先判定语义是否同一 ID，同一则复用，不同则改名后再建，不得制造 `using` 歧义。
8. **名称型 ID 单列**：`modelId` / `toolId` / `analyzerId` / `languageId` 等语义是配置名或常量名而非实体标识，逐项确认后决定是否强类型化，不与实体 ID 混批。

## 分批计划

| 批次 | 范围 | 改动面 | 退出判据 |
|---|---|---|---|
| 1 | `PaneId`（22 处声明 / 6 文件） | `IPaneBackend` 接口、4 个后端实现、`TeammateLayoutManager`、`CreatePaneResult` | 全仓编译 + 相关测试 + 新增 JSON 契约测试通过 |
| 2 | `GoalId`（35 处声明 / 43 文件） | `GoalState`、`IGoalEngine` / `IGoalRegistry` / `IGoalStateStore` / `ITaskRuntime`、`GoalEngine`、`GoalStateStore`、`PersistentGoalRegistry`、`TaskRuntime`、测试 | 同上 |
| 3 | `TeammateId`（57 / 33）与 `SessionId` 周边先做边界收敛（DTO/JSON 先行，接口签名后置） | llm/storage/abstractions | 同上（`TeammateId` 已完成；`SessionId` 边界留批 4） |
| 4 | 高频核心 ID：`SessionId`（774 / 563）、`AgentId`（561 / 356）、`TaskId`（253 / 158）、`TeamId`（187 / 82） | 跨 10+ 域，需全仓编译 + E2E/真机冒烟 | 全仓编译 + 真机 `jcc` 冒烟 + 受影响测试全绿 |
| 5 | `RequestId` / `ToolUseId` / `ToolCallId` / `ClientId` / `QueryId` / `ExecutionId` 等 UUID 或协议型 ID | 按 UUID 型 → class 约定 | 同上 |
| 6 | 长尾（≤4 处声明，246 种）与数值型（约 120 处） | 逐域清理，按域提交 | 同上 |

每批落地后：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed` 编译、相关测试项目全绿、门禁脚本（`Verify-StyleGate.py` / `Verify-DocMetadata.py` / `Verify-TaskNumbering.py`）exit 0，再提交。

## 落地清单（四列验收表）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ids/PaneId.cs`：`readonly record struct PaneId`（`From`/`Parse`/`TryParse`/`IsEmpty`/`Value`）+ `PaneIdJsonConverter`（JSON 裸字符串，null→空标识） | `IPaneBackend` / `ITeammateLayoutManager` 签名、`CreatePaneResult.PaneId`、`TmuxPaneBackend` / `ITerm2PaneBackend` / `InProcessPaneBackend` / `PaneBackendSelector`、`TeammateLayoutManager.TeammateEntry` | 已实现 | 全仓 240 项目编译通过（含分析器）；`TypedIdJsonContractTests` 8/8；`UnifiedSpawnMainAgentTests` 8/8 |
| `ids/GoalId.cs`：`readonly record struct GoalId` + `GoalIdJsonConverter`（JSON 裸字符串，null→空标识） | `GoalState.GoalId`（`GoalId`）、`AgentProfile` / `AgentSpawnOptions` / `AgentDescriptor` / `SubAgentOptions` / `RuntimeTask` / `RuntimeTaskQuery` / `RuntimeTaskInput` / `AgentCreateContext`（`GoalId?`）、`IGoalEngine.RehydrateAsync`、`IGoalRegistry.GetEngine/SetCurrent`、`IGoalStateStore.LoadAsync/DeleteAsync`、`ITaskRuntime.RecoverTasksAsync`、`GoalEngine`（`GenerateGoalId` 返回 `GoalId`）、`GoalStateStore`、`PersistentGoalRegistry`（`ConcurrentDictionary<GoalId, GoalEngine>`）、`ContinuationPromptBuilder`、`GoalStateValidationMiddleware`、`TaskPersistActor` / `TaskRuntime` / `FakeTaskRuntime`、`AgentBase.GetByGoalId`、`SecretaryRegistry` / `TodoService` 边界 `GoalId.From(...)`；15 个项目补 `global using JoinCode.Abstractions.Ids;`；测试改用 `GoalId.From` / `.Value` / `.IsEmpty` | 已实现 | 全仓 240 项目编译通过；`Clock.Tests` Goal 212/212、`Composition.Tests` Goal 74/74、`Integration.Tests` Goal 38/38、`Abs.Core.Tests` `TypedIdJsonContractTests` 8/8 全绿 |
| `ids/TeammateId.cs`：`readonly record struct TeammateId` + `TeammateIdJsonConverter`（JSON 裸字符串，null→空标识） | `IInProcessTeammateTaskExecutor` 全部方法签名与 `GetActiveTeammatesAsync` 返回 `IEnumerable<TeammateId>`、`InProcessTeammateDefinition` / `TeammateCompletedEventArgs` / `TeammateStateSnapshot`、`IPaneBackend` / `ITeammateLayoutManager` 及 4 个后端实现、`TeammateLayoutManager` 字典键、`TeammateRegistry`（字典键 / `GetAllTeammateIds` 返回 `TeammateId[]`）、`TeammateExecutionContext`（`Func<TeammateId, ...>` / 并行字典）、7 个 Teammate 命令记录、`TeammateCleanupHelper` / `TeammateLoopRunner` / `InProcessTeammateTaskExecutor`、`TeammateRegistrationMiddleware` / `TeammateExecutionMiddleware` / `TeammateContinuousModeMiddleware`、`AgentForkMiddleware` / `SubAgentControlToolHandlers` / `TeammatePaneMiddleware` / `DisposePaneMiddleware`、`BackgroundTaskEventPump`、`JccChatSession.BackgroundTasks`、`PlanApprovalMessageRouter`（移除仅存不读的 `string TeammateId` 元组元素）；邮件/任务结果等仍为 string 的对外边界用 `.Value` 显式出口；项目 GlobalUsings 补 `JoinCode.Abstractions.Ids`（含 `native_gui/apps/NativeGui.Host/core/GlobalUsings.cs`） | 已实现 | 全仓 240 项目编译通过；`TypedIdJsonContractTests` 12/12、`Scheduling.Tests` 42/42、`Hands.ToolHandlers.Tests` 11/11、`Agents.Tests` 8/8、`Host.Tests` 28/28、`NativeGui.Host.Tests` 16/16 全绿 |
| `ids/ForkId.cs`：`readonly record struct ForkId` + `ForkIdJsonConverter`（JSON 裸字符串，null→空标识） | `IForkSubAgentManager`（`MergeForkAsync` / `CancelForkAsync` 参数、`ForkSubAgent` / `ForkResult` / `ForkCompletedEventArgs` 的 `ForkId`）、`ForkContext.ForkId`、`ForkValidationMiddleware`（`ForkId.From`）、`ForkPermissionMiddleware`（`.Value` 出口）、`ForkSubAgentManagerActor`（`_entries` 改 `Dictionary<ForkId, ForkEntry>`、8 个命令记录参数改 `ForkId`、`forkId` 生成与全部方法签名改 `ForkId`、`_sharedCache` 仍为 string 键以 `.Value` 存取、`CalculateForkDepth` 用 `ForkId.From(current)` 保持原语义）、`AgentForkMiddleware` / `BackgroundTaskEventPump` / `JccChatSession.BackgroundTasks`（`.Value` / `ForkId.From` 边界）；brain_context_tests / brain_prompts_tests 补 GlobalUsings；测试改用 `ForkId.From` / `.Value` | 已实现 | 全仓 240 项目编译通过；`TypedIdJsonContractTests` 16/16、`Agents.Tests` 26/26、`Brain.Context.Tests` 18/18、`Brain.Prompts.Tests` 6/6、`Hands.ToolHandlers.Tests` 6/6、`Host.Tests` 51/51、`NativeGui.Host.Tests` 16/16 全绿 |
| `ids/TeamId.cs`：`readonly record struct TeamId` + `TeamIdJsonConverter`（JSON 裸字符串，null→空标识） | `ITeamManager`（`TeammateStatus.TeamId` 及 21 处 `teamId` 参数）、`TeamIdentity` / `TeamInfo` / `TeamMessage`、`IChatRoomStore` / `ChatRoomCleanupCandidate`、`MeetingTurnPrompt` / `SystemNoticeFactory` / `TeammateMessageTypes` / `SubAgentContext` / `InProcessTeammateDefinition`、`ITeammateReconnectService` / 7 个 `Team*Command`、`TeamEntity`、`TeammateInitContext`、`AgentCoordinator` / `TeammateReconnectDispatcher`、`TeamToolHandlers`（MCP 边界 `TeamId.From(team_id)`）、`RegisterMessageMiddleware`、`TeamRegistry`（`_rooms` 键 / `_agentToTeam` / `_bySessionId` / `_byTeamName` 值改 `TeamId`，`SnapshotRooms` / `SnapshotAgentToTeam` 返回 typed）、`TeamManager` / `TeamManager.Persistence`（DTO 保持 string 字典，边界 `.Value` / `TeamId.From`）、`FileChatRoomStore` / `ChatRoomViewBuilder` / `MeetingAssembler` / `MeetingControl` / `MeetingTurnRunner`（`_inFlight` 改 `ConcurrentDictionary<TeamId, byte>`）/ `TeammateInitService` / `TeammateReconnectService` / `TeammateStatusBuilder` / `TeamMessageDispatcher`、`RoomCommand` / `RoomSession`（`_cached` 改 `TeamId?`）、`MemoryPaths` / `IMemoryManagementService` / `MemoryManagementService` / `MemoryMgmtActor` / `TeamMemoryPath` / `TeamMemoryPathStore` / `ITeamMemorySyncService` / `TeamMemorySyncService` / `TeamSyncTypes`；测试改用 `TeamId.From` / `.Value` / `TeamId.Empty` | 已实现 | 全仓 240 项目编译通过；`TypedIdJsonContractTests` 20/20、`Agents.Tests` 781/781、`Vault.Memdir.Tests` 501/501、`Composition.Tests` 1758/1758 全绿 |
| `ids/TaskId.cs`：`readonly record struct TaskId` + `TaskIdJsonConverter`（JSON 裸字符串，null→空标识） | `ITaskService` 全量任务方法、`StateDocuments` / `TaskState` / `TaskItem` / `UpdateTaskRequest` / `IEventConsumer`（OnBackgroundTask / OnTaskStarted / OnTaskNotification）/ `BackgroundEventTexts`、`Task*Command`（含 `TaskSetDependencyCommand` / `TaskRemoveDependencyCommand` 的 `DependsOnTaskId`）、`IAgentTaskContext.ParentTaskId`（`TaskId?`）、`ITaskRuntime` / `TaskRuntime` / `TaskService` / `FileBasedTaskService` / `HighWaterMarkManager` / `ParallelTaskScheduler` / `ParallelExecutionEngine` / `TaskExecutor` / `CronScheduler` / `ToolPortingScheduler` / `AgentTaskContext` / `ExecutionContext`（`ConcurrentDictionary<TaskId, byte>` / 返回 `TaskId[]`）、`IToolTaskHost` / `IToolTaskWatchdogMonitor` / `ToolTaskHost` / `ToolTaskWatchdogRegistry` / `ToolTaskWatchdogMonitor` / `LongRunningTaskRegistry`、`SystemActuatorRegistry` / `SystemActuatorCommandContext` / `ForegroundTaskRegistry`、`DreamTaskState` / `IDreamTaskRegistry` / `PersistentDreamTaskRegistry` / `DreamTaskPersistence` / `DreamFeature`、`SdkMessage` / `BackgroundTaskEventPump` / `InProcessEventConsumer`、`TaskToolHandlers`（MCP 边界 `TaskId.From`；空白校验 `IsBlank` 保持原语义）/ `TodoService` / `TasksCommand`、`JccChatSession.BackgroundTasks`、`SubmitBackgroundCommand`；持久化/线上 DTO 与泛用 `Id` 字段（`DreamTaskDto`、`TaskUpdateOptions`、`ScheduledTask.Id`/`Dependencies`、`FileTaskMetadata`、`TaskItem.Id`）保持 string 仅边界转换；测试改用 `TaskId.From` / `.Value` / `TaskId.Empty` | 已实现 | 全仓 240 项目编译通过；`Abs.Core.Tests` 1808/1808（含 `TypedIdJsonContractTests` 24/24）、`Scheduling.Tests` 287/287、`Dream.Tests` 220/220、`Hands.ToolHandlers.Tests` 851/851、`Hands.Shell.Tests` 552/552、`Brain.Other.Tests` 814/814、`Vault.Other.Tests` 408/408、`McpToolDispatch.Tests` 556/556、`Clock.Tests` 319/319、`Pipelines.Tests` 88/88、`Agents.Tests` 781/781、`Vault.Memdir.Tests` 501/501、`Host.Tests` 1591/1591、`Infra.Utils.Tests` 602/602、`Infra.Services.Tests` 443/443、`NativeGui.Host.Tests` 68/68 全绿；`Composition.Tests` 1757/1758（唯一失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 系本机凭据环境导致，与本批无关）；`NativeTui.Host.Tests` 194/195（唯一失败 `SlashCommandSourceTests.Load_GeneratedCatalog_ArgumentValuesFromEngineTruth` 为既有目录漂移，与本批无关） |

| `ids/AgentId.cs`：`readonly record struct AgentId` + `AgentIdJsonConverter`（JSON 裸字符串，null→空标识） | `AgentId` 全仓核心路径：`AgentCoordinator` / `AgentLifecycleManager` / `AgentStateMachine` / `AgentStartTimer` / `AgentWorktreeManager` / `AgentMcpServerManager` / `SubAgentRecoveryStateMachine` / `SubAgentLivenessScanner` / `SubAgentStallDefenseCoordinator` / `ExecutionStatisticsCalculator` / `AgentServiceImpl`、`TeamInfo` / `TeamManager`、`ProgressiveCompactor`、`AgentWorktreeService`、`ReasoningAgent`、`TeammateLoopRunner`、`GoalEngine`、`SystemActuatorBase` / `SessionToolMap` / `SystemActuatorRegistry`、Shell 中间件、`AgentToolHandlers`（MCP 边界 `AgentId.From`）、`BuildQueueService` / `BuildQueueRouter`、`ToolTimeoutNotifier` / `ShakeMessagePollerHostedService`、Slash 命令、`EngineApplicationBuilder` / `SessionController`、CLI Hub 协调与事件消费、MCP/Guard/Scheduling 执行器、NativeGui 边界适配；22 个项目补 `global using JoinCode.Abstractions.Ids;`；保留线上/协议 DTO 与跨层 string 边界（`AgentInfo.Id`、`AgentMsg`、`CoordinatorMessage` / `TeamMessage`、`PendingConfirmationItem`、`IAgentNotificationQueue`、`ToolTaskStartOptions.OwnerAgentId` / `ToolTaskSnapshot.OwnerAgentId`、NativeGui HTTP/DTO、`AgentToolHandlers.ForwardUserInputAsync` MCP 入参）；测试改用 `AgentId.From` / `.Value` / `.IsEmpty` 并新增 4 条 JSON 契约 | 已实现 | 全仓 240 项目编译通过；`Abs.Core.Tests` 1812/1812（含 `TypedIdJsonContractTests` 28/28）、`Agents.Tests` 781/781、`Scheduling.Tests` 287/287、`Hands.ToolHandlers.Tests` 851/851、`Hands.Shell.Tests` 552/552、`Reasoning.Tests` 385/385、`McpToolDispatch.Tests` 556/556、`Clock.Tests` 319/319、`Host.Tests` 1591/1591、`Infra.Services.Tests` 443/443、`Infra.Utils.Tests` 602/602、`NativeGui.Core.Tests` 438/438、`NativeGui.Host.Tests` 68/68、`Abs.Ai.Tests` 116/116、`Abs.Guard.Tests` 141/141、`Abs.Hands.Tests` 65/65、`Llm.Tests` 633/633、`Bridge.Tests` 639/639、`Brain.Context.Tests` 1030/1030、`Brain.Other.Tests` 814/814、`Brain.Prompts.Tests` 247/247、`Guard.Config.Tests` 1557/1557、`Guard.Hooks.Tests` 701/701、`Transport.Impl.Tests` 231/231、`Hands.Api.Tests` 423/423、`Hands.Skills.Tests` 108/108、`Hands.Tests` 421/421、`Mcp.Tests` 447/447、`Pipelines.Tests` 88/88、`Abstractions.Primitives.Tools.Tests` 233/233、`Hub.Tests` 66/66 全绿；`Composition.Tests` 1757/1758（`StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 系本机 Hub 凭据探测返回真实告警所致，与本批无关）；`Guard.Security.Tests` 1541/1544（1 失败 `PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows`，未改该 YAML/解析器，与本批无关） |

| `ids/SessionId.cs`：`readonly record struct SessionId` + `SessionIdJsonConverter`（JSON 裸字符串，null→空标识） | 全仓 570+ 文件：`SessionController`、`ChatCommandContext.SessionId`、`TranscriptSummary.SessionId`、`StateDocuments.SessionDocument.SessionId`、Slash 命令（Clear/Fork/Rename/Resume/Session/Goal/Tasks/Commit/Status/Desktop/Bridge）、Engine/Hub 唤醒与后台任务（BackgroundTaskEventPump、AgentWaker、ToolTimeoutNotifier、ShakeMessagePollerHostedService、ToolTaskWatchdogMonitorHostedService）、Transcript/Goal/Vault 服务与持久化边界、CLI/Engine/CLI startup、NativeGui/NativeTui/Composition 边界、Sync.Integration；项目 GlobalUsings 补 `JoinCode.Abstractions.Ids`；线上/持久化 DTO 与协议边界（`SessionInfo.Id`、`SessionLiteData.Id`、`GuiSessionData.Id`、`DshSessionListItem`/`DshSessionSearchItem`、GUI HTTP DTO、部分 NativeGui 协议模型）保持 string 或仅在边界 `.Value`/`SessionId.From`；测试改用 `SessionId.From`/`.Value`/`.IsEmpty` 并新增 4 条 JSON 契约 | 已实现 | 全仓 240 项目编译通过（含分析器）；`TypedIdJsonContractTests` 32/32；`Abs.Core.Tests` 1830/1830、`Host.Tests` 1591/1591、`NativeGui.Core.Tests` 438/438、`NativeGui.Host.Tests` 68/68、`Agents.Tests` 781/781、`Brain.Context.Tests` 1034/1034、`Brain.Other.Tests` 814/814、`Brain.Prompts.Tests` 252/252、`Vault.Memdir.Tests` 514/514、`Vault.Other.Tests` 408/408、`Sync.Integration.Tests` 23/23、`Integration.Tests`（Goal 过滤）38/38 等全绿；`Composition.Tests` 1758/1759（仅既有 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 本机 Hub 凭据环境失败）、`Guard.Security.Tests` 1541/1544（既有 `PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows`，2 跳过）、`NativeTui.Host.Tests` 194/195（既有 `SlashCommandSourceTests.Load_GeneratedCatalog_ArgumentValuesFromEngineTruth` 目录漂移） |
| `ids/ExecutionId.cs`：`sealed record class ExecutionId`（`From`/`Parse`/`TryParse`/`Value`，null/空白非法）+ `ExecutionIdJsonConverter`（JSON 裸字符串，非字符串/空白抛 `JsonException`，可选属性 null 保持 null） | `IAgentSummaryService` / `AgentSummaryService`（`AgentExecutionSummary.ExecutionId`、`_executions` 字典键、全部执行摘要方法）、`ISandboxManager.ContinueExecutionAsync`、`SandboxExecutionResult.ExecutionId`、`SandboxManager`（`_activeExecutions` 字典键与全部私有执行方法）、`SandboxManager.Execute`（IPC/直连执行链、生成 `ExecutionId.From(Guid.NewGuid().ToString("N")[..16])`）、`AgentSummaryToolHandlers` / `SandboxToolHandlers`（MCP 入参边界 `ExecutionId.From`）；`Abstractions.Guard` / `Guard.Sandbox` 复用 `JoinCode.Abstractions.Ids`；测试改用 `ExecutionId.From` 并新增 4 条 JSON 契约 | 已实现 | 全仓 240 项目编译通过（含分析器）；`Abs.Core.Tests` 1834/1834（含 `TypedIdJsonContractTests` 36/36）、`McpToolDispatch.Tests` 556/556、`Hands.Shell.Tests` 552/552、`Guard.Security.Tests`（Sandbox 过滤）39/39 全绿 |
| `ids/ToolUseId.cs`：`sealed record class ToolUseId`（`Empty`/`IsEmpty`/`From`/`Parse`/`TryParse`/`Value`，null/空串归一化为空标识，保留缺省 DTO 语义）+ `ToolUseIdJsonConverter`（JSON 裸字符串，非字符串 token 抛 `JsonException`，null 保持引用类型 null） | 抽象层（`ToolExecutionEntity`/子类、`AgentCompletedEventArgs`、`AgentTaskNotification`、`TranscriptEntry`、`IEventConsumer`、`ContentReplacementRecord`、`ToolProgressData`、`HookInput`、`SwarmPermissionCallbacks`、`IToolResultFileService`、`IContentReplacementService`/`ChatContentReplacer`、`IPermissionCallbacks`、`ToolResultFileService`）；应用与能力层（CLI `CliEventConsumer`/`SdkMessage`、Transport `NdjsonParser`、`ContentReplacementService`、Shell 执行器/`ShellExecutionMiddleware`、Hook 输入与执行器、权限上下文/队列/日志、`SwarmPermissionCallbackService`、Anthropic 协议转换与适配器、MCP `RemoteMcpToolDispatch`、Bridge DTO/回调、Hub `AnthropicProtocolTranslator`、GitHub 轮询）；边界转换统一 `ToolUseId.From` / `.Value`；测试初始值与断言同步并新增 4 条 JSON 契约 | 已实现 | 全仓 240 项目编译通过（含分析器）；核心相关测试全绿：`Abs.Core.Tests` 1838/1838（JSON 契约 40/40）、`Llm.Tests` 633/633、`Guard.Hooks.Tests` 703/703、`Guard.Config.Tests` 1557/1557、`Brain.Context.Tests` 1034/1034、`Brain.Other.Tests` 814/814、`Hands.Shell.Tests` 552/552、`Hands.ToolHandlers.Tests` 851/851、`Agents.Tests` 781/781、`Bridge.Tests` 639/639、`Mcp.Tests` 447/447、`Infra.Utils.Tests` 602/602（首跑并行 1 例偶发失败，隔离与全量重跑通过）、`Host.Tests` 1591/1591；`Composition.Tests` 1758/1759（已知环境失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`） |
| `ids/ToolCallId.cs`：`sealed record class ToolCallId`（`Empty`/`IsEmpty`/`From`/`Parse`/`TryParse`/`Value`，null/空串归一化为空标识）+ `ToolCallIdJsonConverter`（JSON 裸字符串，非字符串 token 抛 `JsonException`，null 保持引用类型 null） | 抽象层（`AgentActivityEntry`、`QueryStreamChunk`、`AgentStreamChunk`、`IEventConsumer`、`ChatStreamEvent`、`ApiMessageExtensions.ExtractToolCallId`、`ToolCallEntry.BuildToolResultMetadata`、`ToolProgressRelay`、`BridgeMessage`）；应用/集成层（`CliEventConsumer`/`CliEventConsumerState.ToolInputs`、`CliStreamEvent`、`BridgeEventConsumer`、`InProcessEventConsumer`、`SessionControllerState.TurnToolCalls`、`SubagentSelftest`、`PlaceholderChatSession`、`DshWireMessage`/`DshTurnRunner`）；认知层（`ContentReplacementService`、`DiagnosticLogRecorder`、`ChatStreamChunkProcessor`、`MessageHealer`、`MicrocompactService`、`QueryChunkFactory`、`QueryEngine.Iteration`/`ToolExecution`/`Types`）；LLM 适配层（`OpenAITypes`、`OpenAIQueryService`、`PipeQueryService`、`ForkMessageBuilder`）；MockServer（`MockServerConfig`、`ScriptedResponseStrategyBase`、OpenAI/DeepSeek/Responses 策略）；边界统一 `ToolCallId.From` / `.Value`；测试初始值与断言同步并新增 4 条 JSON 契约 | 已实现 | 全仓 240 项目编译通过（含分析器，`20261224-210639-full.log`）；`Abs.Core.Tests` 1842/1842（含 `TypedIdJsonContractTests` 44/44）；`Abs.Ai.Tests` 116/116、`Llm.Tests` 633/633、`Agents.Tests` 781/781、`Bridge.Tests` 639/639、`Vault.Other.Tests` 408/408、`Brain.Context.Tests` 1034/1034、`Brain.Other.Tests` 814/814、`Hands.ToolHandlers.Tests` 851/851、`Host.Tests` 1591/1591、`MockServer.Core.Tests` 94/94、`NativeGui.Core.Tests` 438/438、`Guard.Hooks.Tests` 703/703、`Guard.Config.Tests` 1557/1557、`Hands.Shell.Tests` 552/552、`Mcp.Tests` 447/447、`Infra.Utils.Tests` 602/602、`Integration.Tests`（prefix cache 相关过滤）312/312；`Composition.Tests` 1758/1759（既有环境失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`）、`NativeTui.Host.Tests` 194/195（既有目录漂移 `SlashCommandSourceTests.Load_GeneratedCatalog_ArgumentValuesFromEngineTruth`） |
| `ids/SandboxId.cs`：`sealed record class SandboxId`（`From`/`Parse`/`TryParse`/`Value`，null/空串/空白非法）+ `SandboxIdJsonConverter`（JSON 裸字符串，非字符串或空白抛 `JsonException`，null 保持引用类型 null） | 抽象契约（`ISandboxManager.CurrentSandboxId`/`DestroySandboxAsync`/`GetSandboxInfo`/`ResolvePath`、`ISandboxProvider` 五个方法、`SandboxInfo.SandboxId`）；实现（`SandboxManager`/`SandboxManager.Execute`/`SandboxLifecycleActor`/`SandboxProviderBase`/`SandboxProviderRef`、Process/Docker/Bubblewrap 三提供器；内部字典 `_sandboxToProvider`/`_sandboxes`/`_jobObjects`/`_containerIds` 键统一为 `SandboxId`）；调用方（`SandboxGuardNode`、`FilePathResolver`、`SandboxToolHandlers`）；测试替身与断言（`ShellSandboxPolicyTest`、`SoftSandboxProviderTests`、`SandboxProviderFallbackTests`、`SandboxToggleCommandTest`）；新增 4 条 JSON 契约（总计 48/48） | 已实现 | 全仓 240 项目编译通过（含分析器，`20261224-211329-full.log`）；`Abs.Core.Tests` 1846/1846（含 `TypedIdJsonContractTests` 48/48）；`Guard.Hooks.Tests` 703/703、`Guard.Security.Tests` 1541/1544（1 已知失败 `PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows` + 2 跳过，既有）、`Hands.Shell.Tests` 552/552、`Hands.ToolHandlers.Tests` 851/851、`Mcp.Tests` 447/447、`Composition.Tests` 1758/1759（既有环境失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`） |
| `ids/{NodeId,ActorId,WorkerId,TargetId,StepId,AttachmentId,WorkspaceId,DeviceId,SecretId,PluginId,MemoryId,TodoId,ProcessId}.cs`：13 个 `readonly record struct` 强类型 ID（`Empty`/`IsEmpty`/`From`/`Parse`/`TryParse`/`Value`/`IComparable<T>`，null 与空串归一化为空标识，无隐式 string 转换）+ 各自 `*IdJsonConverter`（JSON 裸字符串，null 反序列化为空标识，非字符串 token 抛 `JsonException`） | **NodeId**：`INode.NodeId`、`INodeRegistry.Register/TryGetNode`、`CommandCategoryNode`/`PromptSectionCategoryNode` 节点工厂、`GoalEngine.Swarm`/`GoalSwarm`/`SwarmControl`/`SwarmNodeState.NodeId`、`CapabilityNodes`、`WriteDefenseService.StepOf`/`BashDefenseService.StepOf`、`WriteDefenseStepNodeFactory`、`CliProfileGate`/`CliToolGate`/`Program.Diagnostics`；**ActorId**：`SystemNoticeFactory.Create`、Actor 运行时（`AsyncFlowIdentity.EnterActorScope`/`UnhandledMessage`）、`EvidenceGraph`；**WorkerId**：`IIntentCollector.ReportAsync/RemoveWorkerAsync`、`IntentReporter`、hot_spot 广播与 `WorkerId?` 断言；**TargetId**：`async_lock` 投递目标、`EvidenceGraph`；**StepId**：写防护链步骤（`WriteDefenseStep`/`WriteDefenseStepNodeFactory`）；**AttachmentId**：`DshTerminalRpcHandlers.RequireAttachment`、附件回执模型；**WorkspaceId**：`DshSessionRpcHandlers`/`DshWorkspaceStore` 会话-工作区绑定；**DeviceId**/**SecretId**：`ITrustedDeviceStore`/`IWorkSecretStore` 及信任设备/工作密钥工具结果；**PluginId**：`CapabilityPluginCatalog`/`PluginFactory` 插件目录；**MemoryId**：`MemoryManagementService.GetMemoryFilePath`、`AssistantDailyLog.RelatedMemoryId`、`MemoryExtensionToolHandlers`；**TodoId**：`ITodoService.UpdateTodoAsync` 等 Todo 链；**ProcessId**：系统执行器进程标识。复合名别名复用已有类型（`parentAgentId`/`targetAgentId` → `AgentId`、`parentSessionId` → `SessionId`、`subTaskId`/`ParentTaskId` → `TaskId`、`graphNodeId` → `NodeId`）；明确保留 string：模型名、`toolId`、`languageId`、`analyzerId`、`ConsumerId`、`PartId`、`RuleId`、`groupId`、`policyId`、`userId`、`ItemId`、`CallId`、`EventId`（与 `Microsoft.Extensions.Logging.EventId` 冲突） | 已实现 | 全仓编译 247 个项目输出 exit 0（0 警告 0 错误，日志 `.xxx/logs/build/20261225-061639-full.log`）；`Abs.Core.Tests` 1953/1953（含 `TypedIdJsonContractTests` 152/152，新增 13 类型 × 4 条 JSON 契约）；其余 30 个受影响测试项目见验证记录（唯一失败为既有 `Composition.Tests.StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 与既有 `NativeTui.Host.Tests.SlashCommandSourceTests.Load_GeneratedCatalog_ArgumentValuesFromEngineTruth`；`Plugins.Tests` 5 条因原生示例插件 DLL 未发布触发 `Xunit.SkipException` 环境跳过） |

## 验证记录

- 盘点：Python 扫描 `modules/**/*.cs`（排除 `obj`/`bin`），得到 361 种 / 4453 处声明 / 22711 处引用 / 137 个 csproj；逐处清单 `.xxx/id-scan/string-id-occurrences.tsv`。
- 首批（PaneId）增量编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -IncludeUntracked -NoAnalyzers` → `[build] 通过：4 个项目，用时 00:24.36`，退出码 0。
- 第二批（GoalId）增量编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -IncludeUntracked -NoAnalyzers` → `[build] 通过：240 个项目，用时 00:14.43`，退出码 0。
- 强类型 ID JSON 线上契约测试（PaneId + GoalId）：`dotnet test test/unit/abs.core.tests/Abs.Core.Tests.csproj --no-build --filter "FullyQualifiedName~TypedIdJsonContractTests"` → 通过 8 / 失败 0 / 跳过 0。
- Goal 相关测试：
  - `dotnet test modules/storage/clock_tests/Clock.Tests.csproj --no-build --filter "FullyQualifiedName~Goal"` → 通过 212 / 失败 0。
  - `dotnet test modules/composition/composition_tests/Composition.Tests.csproj --no-build --filter "FullyQualifiedName~Goal"` → 通过 74 / 失败 0。
  - `dotnet test test/integration/integration.tests/Integration.Tests.csproj --no-build --filter "FullyQualifiedName~Goal"` → 通过 38 / 失败 0。
  - `dotnet test modules/llm/agents_tests/Agents.Tests.csproj --no-build --filter "FullyQualifiedName~UnifiedSpawnMainAgentTests"` → 通过 8 / 失败 0。
- 全仓带分析器编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 02:17.88`，退出码 0。
- 门禁：`Verify-StyleGate.py`（0 问题）、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`Verify-DocMetadata.py --check-index` 修正 `docs/README.md` task 计数（215→216）后通过。
- 真机 `jcc` 冒烟：`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe --version` → `JoinCode v1.0.0.0` / `运行时: .NET 10.0.9`，退出码 0；`jcc.exe --help` → 正常打印用法，退出码 0。
- 第三批（TeammateId）增量编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -IncludeUntracked -NoAnalyzers` → `[build] 通过：14 个项目，用时 00:07.65`，退出码 0；全仓 `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 00:15.17`，退出码 0。
- TeammateId 相关测试（全部 `--no-build`）：
  - `test/unit/abs.core.tests/Abs.Core.Tests.csproj --filter "FullyQualifiedName~TypedIdJsonContractTests"` → 通过 12 / 失败 0。
  - `modules/storage/scheduling_tests/Scheduling.Tests.csproj --filter "FullyQualifiedName~Teammate|FullyQualifiedName~TaskRuntime"` → 通过 42 / 失败 0。
  - `modules/cognition/hands_tool_handlers_tests/Hands.ToolHandlers.Tests.csproj --filter "FullyQualifiedName~SubAgent|FullyQualifiedName~AgentFork"` → 通过 11 / 失败 0。
  - `modules/llm/agents_tests/Agents.Tests.csproj --filter "FullyQualifiedName~UnifiedSpawnMainAgentTests|FullyQualifiedName~TeammateLayout|FullyQualifiedName~TeammatePane|FullyQualifiedName~DisposePane"` → 通过 8 / 失败 0。
  - `test/unit/host.tests/Host.Tests.csproj --filter "FullyQualifiedName~BackgroundTaskEventPumpTests"` → 通过 28 / 失败 0。
  - `native_gui/tests/native_gui.host.tests/NativeGui.Host.Tests.csproj --filter "FullyQualifiedName~Background|FullyQualifiedName~SubSession"` → 通过 16 / 失败 0。
- 第四批（ForkId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 00:14.41`，退出码 0。
- ForkId 相关测试（全部 `--no-build`）：
  - `test/unit/abs.core.tests/Abs.Core.Tests.csproj --filter "FullyQualifiedName~TypedIdJsonContractTests"` → 通过 16 / 失败 0。
  - `modules/llm/agents_tests/Agents.Tests.csproj --filter "FullyQualifiedName~ForkSubAgentManagerActorTests|FullyQualifiedName~UnifiedSpawnMainAgentTests"` → 通过 26 / 失败 0。
  - `modules/cognition/brain_context_tests/Brain.Context.Tests.csproj --filter "FullyQualifiedName~ExtractMemoriesCallbackTests|FullyQualifiedName~MagicDocsManagerTests"` → 通过 18 / 失败 0。
  - `modules/cognition/brain_prompts_tests/Brain.Prompts.Tests.csproj --filter "FullyQualifiedName~PromptSuggestionCallbackTests"` → 通过 6 / 失败 0。
  - `modules/cognition/hands_tool_handlers_tests/Hands.ToolHandlers.Tests.csproj --filter "FullyQualifiedName~AgentForkMiddlewareTests|FullyQualifiedName~SubAgent"` → 通过 6 / 失败 0。
  - `test/unit/host.tests/Host.Tests.csproj --filter "FullyQualifiedName~BackgroundTaskEventPumpTests|FullyQualifiedName~BridgeServeLoopTests"` → 通过 51 / 失败 0。
  - `native_gui/tests/native_gui.host.tests/NativeGui.Host.Tests.csproj --filter "FullyQualifiedName~Background|FullyQualifiedName~SubSession"` → 通过 16 / 失败 0。
- 第五批（TeamId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 00:15.01`，退出码 0。
- TeamId 相关测试（全部 `--no-build`）：
  - `test/unit/abs.core.tests/Abs.Core.Tests.csproj --filter "FullyQualifiedName~TypedIdJsonContractTests"` → 通过 20 / 失败 0。
  - `modules/llm/agents_tests/Agents.Tests.csproj`（全量）→ 通过 781 / 失败 0。
  - `modules/storage/vault_memdir_tests/Vault.Memdir.Tests.csproj`（全量）→ 通过 501 / 失败 0。
  - `modules/composition/composition_tests/Composition.Tests.csproj`（全量）→ 通过 1758 / 失败 0。
- 第五批门禁：`Verify-StyleGate.py` / `Verify-DocMetadata.py --check-index` / `Verify-TaskNumbering.py` / `Verify-LineEndings.py` / `Verify-JccaRegulation.py` 全部 exit 0；真机 `jcc.exe --version` → `JoinCode v1.0.0.0` / 运行时 `JoinCode v1.0.0.0`（.NET 10.0.9）。
- 第六批（TaskId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 00:35.40`，退出码 0。
- TaskId 相关测试（全部 `--no-build`）：
  - `test/unit/abs.core.tests/Abs.Core.Tests.csproj`（全量，含 `TypedIdJsonContractTests` 24/24）→ 通过 1808 / 失败 0。
  - `modules/storage/scheduling_tests/Scheduling.Tests.csproj`（全量）→ 通过 287 / 失败 0。
  - `modules/services/dream_tests/Dream.Tests.csproj`（全量）→ 通过 220 / 失败 0。
  - `modules/cognition/hands_tool_handlers_tests/Hands.ToolHandlers.Tests.csproj`（全量）→ 通过 851 / 失败 0。
  - `modules/cognition/hands_shell_tests/Hands.Shell.Tests.csproj`（全量）→ 通过 552 / 失败 0。
  - `modules/cognition/brain_other_tests/Brain.Other.Tests.csproj`（全量）→ 通过 814 / 失败 0。
  - `modules/storage/vault_other_tests/Vault.Other.Tests.csproj`（全量）→ 通过 408 / 失败 0。
  - `modules/mcp/mcp_tool_dispatch_tests/McpToolDispatch.Tests.csproj`（全量）→ 通过 556 / 失败 0。
  - `modules/storage/clock_tests/Clock.Tests.csproj`（全量）→ 通过 319 / 失败 0。
  - `modules/composition/pipelines_tests/Pipelines.Tests.csproj`（全量）→ 通过 88 / 失败 0。
  - `modules/llm/agents_tests/Agents.Tests.csproj`（全量）→ 通过 781 / 失败 0。
  - `modules/storage/vault_memdir_tests/Vault.Memdir.Tests.csproj`（全量）→ 通过 501 / 失败 0。
  - `test/unit/host.tests/Host.Tests.csproj`（全量）→ 通过 1591 / 失败 0。
  - `test/unit/infra.tests/utils/Infra.Utils.Tests.csproj`（全量）→ 通过 602 / 失败 0；`test/unit/infra.tests/services/Infra.Services.Tests.csproj`（全量）→ 通过 443 / 失败 0。
  - `native_gui/tests/native_gui.host.tests/NativeGui.Host.Tests.csproj`（全量）→ 通过 68 / 失败 0。
  - `modules/composition/composition_tests/Composition.Tests.csproj`（全量）→ 通过 1757 / 失败 1（`StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`，输出显示本机环境变量/凭据被上游拒绝，与本批无关）。
  - `native_tui/tests/NativeTui.Host.Tests/NativeTui.Host.Tests.csproj`（全量）→ 通过 194 / 失败 1（`SlashCommandSourceTests.Load_GeneratedCatalog_ArgumentValuesFromEngineTruth`，实际目录多出 `where`/`check`，属既有目录漂移，与本批无关）。
- 第六批门禁：`Verify-StyleGate.py` / `Verify-DocMetadata.py --check-index` / `Verify-TaskNumbering.py` / `Verify-LineEndings.py` / `Verify-JccaRegulation.py` 全部 exit 0；真机 `jcc.exe --version` → `JoinCode v1.0.0.0` / 运行时 `.NET 10.0.9`，退出码 0。
- 未验证路径：真机 `jcc.exe` 交互式后台任务/梦境/调度全链路冒烟未在本批执行（本轮变更已由 240 项目全仓编译 + 17 个测试项目 9700+ 条测试覆盖）；后续批 7~10（UUID/协议型、AgentId、SessionId、长尾与数值型）待推进。
真机 `jcc.exe` 交互式 Goal / 队友 / Fork 循环端到端冒烟未在本批次执行（本轮变更均为签名/值类型替换，已由 240 项目编译 + 139 条相关测试覆盖调用面）；后续批 4~6（SessionId/AgentId/TaskId/TeamId/UUID 型/长尾）未开始。

- 第七批（AgentId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 01:48.05`，退出码 0（日志 `.xxx/logs/build/20261224-080345-full.log`）。
- 其余 31 个测试项目逐项目 `dotnet build` 全部通过；`Hub.Tests` / `Abstractions.Primitives.Tools.Tests` 等未在首轮测试清单中的项目补跑并修复编译/断言后全绿。
- AgentId 相关测试（全部 `--no-build`）：`Abs.Core.Tests` 1812/1812（含 `TypedIdJsonContractTests` 28/28，新增 AgentId JSON 契约 4 条）、`Agents.Tests` 781/781、`Scheduling.Tests` 287/287、`Hands.ToolHandlers.Tests` 851/851、`Hands.Shell.Tests` 552/552、`Reasoning.Tests` 385/385、`McpToolDispatch.Tests` 556/556、`Clock.Tests` 319/319、`Host.Tests` 1591/1591、`Infra.Services.Tests` 443/443、`Infra.Utils.Tests` 602/602、`NativeGui.Core.Tests` 438/438、`NativeGui.Host.Tests` 68/68、`Abs.Ai.Tests` 116/116、`Abs.Guard.Tests` 141/141、`Abs.Hands.Tests` 65/65、`Llm.Tests` 633/633、`Bridge.Tests` 639/639、`Brain.Context.Tests` 1030/1030、`Brain.Other.Tests` 814/814、`Brain.Prompts.Tests` 247/247、`Guard.Config.Tests` 1557/1557、`Guard.Hooks.Tests` 701/701、`Transport.Impl.Tests` 231/231、`Hands.Api.Tests` 423/423、`Hands.Skills.Tests` 108/108、`Hands.Tests` 421/421、`Mcp.Tests` 447/447、`Pipelines.Tests` 88/88、`Abstractions.Primitives.Tools.Tests` 233/233（测试项目名 CliNodes.Tests）、`Hub.Tests` 66/66 全绿；`Composition.Tests` 1757/1758（唯一失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`：本机 Hub 凭据探测返回上游拒绝告警，替换了预期「由本机 Hub 管理」文案，与本批无关）；`Guard.Security.Tests` 1541/1544（唯一失败 `PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows`，未修改该 YAML/解析器，与本批无关）。
- 第七批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；真机 `jcc.exe --version` → `JoinCode v1.0.0.0` / 运行时 `.NET 10.0.9`，退出码 0。
- 未验证路径：真机 `jcc.exe` 交互式 Agent 协调/Team/Swarm 全链路未在本批执行（由 240 项目全仓编译 + 40 余个测试项目覆盖）；后续批 8~10（SessionId、长尾与数值型、UUID/协议型）待推进。

<!-- 🤖 Auto Decision: AgentId 采用 `readonly record struct` + `AgentIdJsonConverter`（JSON 裸字符串，null→空标识），与 GoalId/TeamId/TaskId 一致；替代方案为 class 或隐式 string 转换，因值语义零分配且隐式转换会放过裸字符串穿透故不取；验证：240 项目编译 + 4 条 JSON 契约 + 相关测试全绿。 -->
<!-- 🤖 Auto Decision: NativeGui 层回退 DTO/handler 的 AgentId 强类型化，保留 UI HTTP/DTO 字符串线格式，仅在 `DshAgentRunTracker` / `DshPendingConfirmationBroker` / `DshTranscriptProjector` / `JccChatSession.BackgroundTasks` / `DshSmokeRunner` 与测试边界做 `.Value` / `AgentId.From` 转换；替代方案为把 30 个 GUI DTO 全部改 AgentId，会同时改变 JSON 线格式并产生 174 条边界适配错误、扩大本批范围故不取；验证：NativeGui 两个测试项目 506/506 全绿。 -->
<!-- 🤖 Auto Decision: `IAgentNotificationQueue` 保留 `string?` 参数与 `AgentInfo.Id` / `AgentMsg` / `CoordinatorMessage` / `TeamMessage` / `PendingConfirmationItem` / `ToolTaskStartOptions.OwnerAgentId` / `ToolTaskSnapshot.OwnerAgentId` 等线上/协议 DTO 为 string，只在调用边界显式转换；替代方案为全量改 DTO，会改变序列化契约与跨层协议兼容性故不取；验证：全仓 240 项目编译与相关测试通过。 -->
<!-- 🤖 Auto Decision: `AgentToolHandlers.ForwardUserInputAsync` 参数保持 `string agentId`（MCP 工具生成器仅支持 string 参数），方法内 `AgentId.From(agentId)` 后再做校验与服务调用；替代方案为改参数类型，会破坏生成器契约故不取；验证：Hands.ToolHandlers.Tests 851/851 全绿。 -->
<!-- 🤖 Auto Decision: `AgentWorktreeManager.TryCreateWorktreeViaHookAsync` hook payload 序列化改为 `agentId.Value`，避免 AgentId 传入 String JsonTypeInfo 抛异常被 catch 导致 WorktreeCreate hook 不触发；替代方案为新增 AgentId JsonTypeInfo，但 hook 协议线上格式即裸字符串且最小改动优先故不取；验证：Agents.Tests 781/781 全绿。 -->

<!-- 🤖 Auto Decision: `ForkSubAgentManagerActor._sharedCache` 继续以 `string` 为键（父会话 ID 与 ForkId 共享同一缓存表），ForkId 入表处显式 `.Value`；替代方案为改造成独立 `Dictionary<ForkId, ...>` + 父会话表，因会话 ID 尚未强类型化、拆表会扩大本批范围且改动合并语义故不取；验证：Fork 相关 139 条测试全绿。 -->
<!-- 🤖 Auto Decision: `CalculateForkDepth` 中 `_entries.TryGetValue(parentSessionId)` 改用 `ForkId.From(current)` 保留原字符串查表语义而非改为父会话索引，因既有逻辑依赖旧键结构、语义修正不属于本批范围；验证：240 项目编译 + Fork 相关测试通过。 -->

<!-- 🤖 Auto Decision: `PlanApprovalMessageRouter._teammateRoutings` 中只存不读的 `string TeammateId` 元组元素直接移除，只保留路由循环列表；替代方案为改成 `TeammateId` 字段，因值从未被读取、保留徒增类型噪音故不取；验证：240 项目全仓编译通过。 -->

<!-- 🤖 Auto Decision: 采用 `readonly record struct` + `From`/`Value`/`IsEmpty` 无隐式转换，JSON 用自带转换器保持裸字符串；替代方案为 class 或隐式转换，因值语义零堆分配且隐式转换会放过裸字符串穿透故不取；验证：240 项目全仓编译 + 8/8 JSON 契约 + 330+ 相关测试全绿。 -->
<!-- 🤖 Auto Decision: `PersistentGoalRegistry._currentGoalId` 由 `volatile string?` 改为 `GoalId?`（去掉 volatile），可用性判空改 `is { } current` / `IsEmpty ? null`；替代方案为保留 string? 字段在访问处转换，因保留裸字符串字段与目标相悖故不取；验证：Goal 相关集成测试 38/38 通过。 -->

<!-- 🤖 Auto Decision: `TeamStateData` 的 `TeamMembers` / `TeamMessages` / `TeamMemberDetails` / `AgentToTeam` / `SpeakingModes` / `RoundRobins` / `MeetingBudgets` 保持 `string` 键与 `string` 值，仅在 `TeamManager.Persistence` 存取边界 `.Value` / `TeamId.From` 转换；替代方案为把 DTO 字典键改为 `TeamId`，但 System.Text.Json 非 string 键会改变 `state.json` 线上格式并破坏历史数据兼容，故不取；验证：240 项目编译通过。 -->
<!-- 🤖 Auto Decision: `TeamRegistry.SnapshotRooms` / `SnapshotAgentToTeam` 返回 `TeamId` 强类型字典，`TeamManager.Persistence` 负责落盘转换；替代方案为保留 string 键快照再在各调用点转换，因会把裸字符串带回内部边界故不取；验证：Agents.Tests 781/781 通过。 -->
<!-- 🤖 Auto Decision: `MeetingTurnRunner._inFlight` 由 `ConcurrentDictionary<string, byte>`（Ordinal 比较器）改为 `ConcurrentDictionary<TeamId, byte>`（默认比较器，record struct 的 string 字段等值语义即 Ordinal）；替代方案为保留 string 键并在边界 `.Value`，因该字典纯内部去重表无线上格式约束故不取；验证：相关测试通过。 -->
<!-- 🤖 Auto Decision: `AgentPromptBuilder.AppendTeamContextAsync` 继续以 `TeamId.From(currentCtx.SessionId)` 调用 `BuildInitContextAsync`，保留原有按会话 ID 查团队的语义；替代方案为改用 `currentCtx.TeamId`，属行为变更超出强类型替换范围故不取；验证：240 项目编译通过。 -->

<!-- 🤖 Auto Decision: TaskId 采用与 TeamId 相同的 `readonly record struct` + `TaskIdJsonConverter`（null→空标识，JSON 裸字符串）；替代方案为 class，因值类型零分配、字典键等值语义稳定且与前五批一致故不取。 -->
<!-- 🤖 Auto Decision: 持久化/线上 DTO 与泛用 `Id` 字段（`DreamTaskDto`、`TaskUpdateOptions`、`ScheduledTask.Id`/`Dependencies`、`FileTaskMetadata`、`TaskItem.Id`）保持 string，只在边界 `.Value` / `TaskId.From` 转换；替代方案为全部改成 TaskId，会改变 JSON/持久化格式并扩大泛用 Id 改造范围，故不取。 -->
<!-- 🤖 Auto Decision: `TaskRuntime` / `TaskService` 内部依赖图沿用 `ConcurrentDag<string>`，节点/边写入处取 `taskId.Value`；替代方案为把 DAG 泛型改为 `TaskId`，因涉及共享数据结构与更广泛型约束，留待后续评估故不取。 -->
<!-- 🤖 Auto Decision: `TaskToolHandlers.ValidateCommand` 用 `IsBlank(TaskId)`（`string.IsNullOrWhiteSpace(id.Value)`）保留原有空白即空诊断语义；替代方案为改 `TaskId.IsEmpty`（只判 null/空），会让 `"  "` 绕过校验导致测试回归，故不取。 -->
<!-- 🤖 Auto Decision: `ForegroundTaskRegistry` 基类改为 `MapRegistry<TaskId, ISystemActuatorCommandContext>`，`BackgroundAll()` 返回 `IEnumerable<string>`（`.Value` 出口）；`LongRunningTaskRegistry` / `ToolTaskWatchdogRegistry` 改 TaskId 键后去掉 `StringComparer.OrdinalIgnoreCase`（生成 ID 均为小写、record struct 默认 Ordinal 等值）；替代方案为保留 string 字典键，因会把裸字符串带回内部状态故不取。 -->

- 第八批（SessionId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 01:45.66`，退出码 0（日志 `.xxx/logs/build/20261224-201741-full.log`）。
- SessionId 相关测试（全部 `--no-build`，除修复后重建 4 个测试项目）：
  - `test/unit/abs.core.tests/Abs.Core.Tests.csproj`（全量，含 `TypedIdJsonContractTests` 32/32，新增 SessionId JSON 契约 4 条）→ 通过 1830 / 失败 0。
  - `test/unit/host.tests/Host.Tests.csproj`（全量）→ 通过 1591 / 失败 0。
  - `tests/native_gui.core.tests/NativeGui.Core.Tests.csproj` → 通过 438 / 失败 0；`native_gui.host.tests/NativeGui.Host.Tests.csproj` → 通过 68 / 失败 0。
  - `modules/llm/agents_tests/Agents.Tests.csproj`（全量）→ 通过 781 / 失败 0。
  - `modules/cognition/brain_context_tests/Brain.Context.Tests.csproj` → 通过 1034 / 失败 0；`brain_other_tests/Brain.Other.Tests.csproj` → 通过 814 / 失败 0；`brain_prompts_tests/Brain.Prompts.Tests.csproj` → 通过 252 / 失败 0。
  - `modules/cognition/hands_shell_tests/Hands.Shell.Tests.csproj` → 通过 552 / 失败 0；`hands_tool_handlers_tests/Hands.ToolHandlers.Tests.csproj` → 通过 851 / 失败 0；`test/unit/hands.tests/Hands.Tests.csproj` → 通过 421 / 失败 0。
  - `modules/storage/clock_tests/Clock.Tests.csproj` → 通过 319 / 失败 0；`scheduling_tests/Scheduling.Tests.csproj` → 通过 287 / 失败 0；`vault_memdir_tests/Vault.Memdir.Tests.csproj` → 通过 514 / 失败 0；`vault_other_tests/Vault.Other.Tests.csproj` → 通过 408 / 失败 0。
  - `modules/services/bridge_tests/Bridge.Tests.csproj` → 通过 639 / 失败 0；`dream_tests/Dream.Tests.csproj` → 通过 228 / 失败 0；`mcp/mcp_tests/Mcp.Tests.csproj` → 通过 447 / 失败 0；`modules/llm/reasoning_tests/Reasoning.Tests.csproj` → 通过 385 / 失败 0；`composition/pipelines_tests/Pipelines.Tests.csproj` → 通过 88 / 失败 0。
  - `test/unit/infra.tests/services/Infra.Services.Tests.csproj` → 通过 443 / 失败 0；`infra.tests/utils/Infra.Utils.Tests.csproj` → 通过 602 / 失败 0；`test/mock/sync.integration.tests/Sync.Integration.Tests.csproj` → 通过 23 / 失败 0；`test/integration/integration.tests/Integration.Tests.csproj --filter FullyQualifiedName~Goal` → 通过 38 / 失败 0。
  - `modules/abstractions/async_lock_tests/AsyncLock.Tests.csproj` → 通过 546 / 失败 0；`modules/async_primitives/transport_impl_tests/Transport.Impl.Tests.csproj` → 通过 231 / 失败 0；`modules/guard/guard_hooks_tests/Guard.Hooks.Tests.csproj` → 通过 703 / 失败 0。
  - 既有失败（与本批无关，与 AgentId 批次一致）：`Composition.Tests` 1758/1759（`StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing` 为本机 Hub 凭据探测告警导致）、`Guard.Security.Tests` 1541/1544（`PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows`，2 跳过）、`NativeTui.Host.Tests` 194/195（`SlashCommandSourceTests.Load_GeneratedCatalog_ArgumentValuesFromEngineTruth` 既有目录漂移）。
- 第八批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；真机 `jcc.exe --version` → `JoinCode v1.0.0.0` / 运行时 `.NET 10.0.9`，`jcc.exe --help` 正常打印用法，退出码均为 0。
- 未验证路径：`Integration.Tests` 仅跑 Goal 过滤 38/38（全量因前置未执行）；MockServer/E2E/桌面集成测试未在本批执行；真机 `jcc.exe` 交互式会话/后台任务/Session 全链路端到端冒烟未在本批执行（本轮变更由 240 项目全仓编译 + 相关测试覆盖）。

<!-- 🤖 Auto Decision: SessionId 采用 `readonly record struct` + `SessionIdJsonConverter`（JSON 裸字符串，null→空标识），与 PaneId/GoalId/TeammateId/ForkId/TeamId/TaskId/AgentId 一致；替代方案为 class 或隐式 string 转换，因值语义零分配且不允许裸字符串穿透故不取；验证：240 项目编译 + 4 条 JSON 契约 + 相关测试全绿。 -->
<!-- 🤖 Auto Decision: 线上/持久化 DTO 与协议边界（SessionInfo.Id、SessionLiteData.Id、GuiSessionData.Id、DshSessionListItem/SearchItem、NativeGui HTTP/审计 DTO 等）保持 string，仅在边界 `.Value` / `SessionId.From` 转换；替代方案为全量改 DTO 会改变 JSON 线格式并扩大改动面故不取；验证：NativeGui 两个测试项目 506/506 与全仓编译通过。 -->
<!-- 🤖 Auto Decision: `SessionController` 的 `turnSessionId` 解析改为 `contextManager.SessionId is { } contextSessionId && !contextSessionId.IsEmpty ? contextSessionId : _sessionId`，因为 SessionId 为非空结构体后 `??` 不再将空标识视为缺省；替代方案为保留 `??` 会在 contextManager 未设置 SessionId 时以空标识覆盖构造参数，验证：Host.Tests 1591/1591 通过。 -->
<!-- 🤖 Auto Decision: `JccChatSession` 公开边界方法与 NativeGui 背景任务 DTO 保持 string，内部 `SessionId.From` / `.Value` 转换；替代方案为改接口签名会波及 NativeGui 协议/DTO 与全部调用方，超出本批范围故不取；验证：NativeGui.Host.Tests 68/68、NativeGui.Core.Tests 438/438 全绿。 -->

- 第九批（ExecutionId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 01:35.66`，退出码 0（日志 `.xxx/logs/build/20261224-202943-full.log`）。
- ExecutionId 相关测试（`--no-build`）：`Abs.Core.Tests`（全量，含 `TypedIdJsonContractTests` 36/36，新增 ExecutionId JSON 契约 4 条）→ 通过 1834 / 失败 0；`McpToolDispatch.Tests`（全量）→ 通过 556 / 失败 0；`Hands.Shell.Tests`（全量）→ 通过 552 / 失败 0；`Guard.Security.Tests --filter FullyQualifiedName~Sandbox` → 通过 39 / 失败 0。
- 第九批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；真机 `jcc.exe --version` → `JoinCode v1.0.0.0` / 运行时 `.NET 10.0.9`，`jcc.exe --help` 正常打印用法，退出码均为 0。
- 未验证路径：ExecutionId 仅覆盖沙箱与代理摘要调用面，未跑真机 `jcc.exe` 交互式沙箱超时继续/强制停止全链路；由 240 项目编译与相关 2981 条测试覆盖调用面。

<!-- 🤖 Auto Decision: ExecutionId 采用 `sealed record class`（引用语义类）而非 struct，以符合 UUID/协议型 ID 统一为类的约定；因既有值包含 8/16 位截断十六进制 GUID 片段及 MCP 测试的任意外部令牌（如 `exec-1`），类内封装 `string Value` 并校验非空白，不强制解析为 `Guid`；替代方案为强转 `Guid` 或改为 struct，前者会破坏既有 8/16 位令牌格式与测试，后者违背 UUID 型 → class 约定故不取；验证：240 项目编译 + 36/36 JSON 契约 + 相关测试全绿。 -->
<!-- 🤖 Auto Decision: `ExecutionIdJsonConverter` 使用默认 `HandleNull=false`，由序列化框架处理 null（可空属性保持 null、序列化写 null），转换器只校验非字符串/空白值；曾试 `HandleNull=true` 并在 `Write` 显式写 null，但会让可空属性反序列化 null 时进入 `Read` 抛异常，故改为默认语义；验证：ExecutionId JSON 契约 4/4（含可空属性缺省反序列化为 null）通过。 -->
<!-- 🤖 Auto Decision: MCP 工具处理器入参（`SandboxToolHandlers.SandboxExecContinueAsync`、`AgentSummaryToolHandlers.AgentExecutionDetailAsync`）保持 `string` 参数（工具生成器仅支持 string），在空白校验后边界 `ExecutionId.From(...)` 转强类型；替代方案为改参数类型会破坏 MCP 工具参数生成契约故不取；验证：McpToolDispatch.Tests 556/556 全绿。 -->

- 第十批（ToolUseId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 00:21.23`，退出码 0（日志 `.xxx/logs/build/20261224-204829-full.log`）。
- 第十批相关测试（`--no-build`）：`Abs.Core.Tests`（全量，含 `TypedIdJsonContractTests` 40/40，新增 ToolUseId JSON 契约 4 条）→ 1838/1838；`Llm.Tests` 633/633；`Guard.Hooks.Tests` 703/703；`Guard.Config.Tests` 1557/1557；`Brain.Context.Tests` 1034/1034；`Brain.Other.Tests` 814/814；`Hands.Shell.Tests` 552/552；`Hands.ToolHandlers.Tests` 851/851；`Agents.Tests` 781/781；`Bridge.Tests` 639/639；`Mcp.Tests` 447/447；`Infra.Utils.Tests` 602/602（`ToolExecutionEntityRegistryTests.GetByToolName_ExcludesOtherToolNames` 首跑并行偶发失败，隔离单测与全量重跑均通过）；`Host.Tests` 1591/1591；`Composition.Tests` 1758/1759（既有环境相关失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`）。
- 第十批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；真机 `jcc.exe --version` → `JoinCode v1.0.0.0` / 运行时 `.NET 10.0.9`（退出码 0）。
- 未验证路径：ToolUseId 已覆盖生产编译与上述 11,000+ 条核心测试；未单独跑真机 `jcc.exe` 交互链路与完整 MockServer/E2E（与既有批次一致，交收尾批次补齐）。

<!-- 🤖 Auto Decision: ToolUseId 采用 `sealed record class` 并保留 `Empty`/`IsEmpty`，而非非空强制结构：它是 LLM 协议不透明令牌（`toolu_...` 等），既有 DTO（`AnthropicTypes`、`SdkMessage`、`ToolProgressData` 等）大量以 `string.Empty` 作为缺省值，且可选字段用 null 表示缺省；替代方案为强制非空 struct 会让缺省 DTO 反序列化/构造失败和大量行为变更故不取；验证：240 项目编译 + 40/40 JSON 契约 + 相关测试全绿。 -->
<!-- 🤖 Auto Decision: ToolUseId JSON 转换器保持 `HandleNull=false`，只转换字符串 token：空串归一化 `ToolUseId.Empty`，null 由 Serializer 按引用类型保持 null；替代方案为 `HandleNull=true` 拒绝 null 会破坏可空字段缺省（已在 ExecutionId 踩坑）故不取；验证：ToolUseId JSON 契约 4/4（含空串与 null）通过。 -->
<!-- 🤖 Auto Decision: 工具执行/权限/LLM 适配层保留 `ToolId` 与 `ToolCallId` 之间显式边界转换（`ToolUseId.From(...)` / `.Value`），不把既有 `ToolCallId` 字符串一并别名成 ToolUseId：二者在项目中分别表示协议 tool_use id 与调用链 id，合并会混淆语义；替代方案为批量替换所有 ToolCallId 类型会超本批范围并改变协议层语义故不取；验证：编译与相关测试全绿。 -->

- 第十一批（ToolCallId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 00:14.58`，退出码 0（日志 `.xxx/logs/build/20261224-210639-full.log`）。
- 第十一批相关测试（`--no-build`）：`Abs.Core.Tests`（全量，含 `TypedIdJsonContractTests` 44/44，新增 ToolCallId JSON 契约 4 条）→ 1842/1842；`Abs.Ai.Tests` 116/116；`Llm.Tests` 633/633；`Agents.Tests` 781/781；`Bridge.Tests` 639/639；`Vault.Other.Tests` 408/408；`Brain.Context.Tests` 1034/1034；`Brain.Other.Tests` 814/814；`Hands.ToolHandlers.Tests` 851/851；`Host.Tests` 1591/1591；`MockServer.Core.Tests` 94/94；`NativeGui.Core.Tests` 438/438；`Guard.Hooks.Tests` 703/703；`Guard.Config.Tests` 1557/1557；`Hands.Shell.Tests` 552/552；`Mcp.Tests` 447/447；`Infra.Utils.Tests` 602/602；`Integration.Tests --filter "FullyQualifiedName~MessageHealing|FullyQualifiedName~ContextFoldSnip|FullyQualifiedName~PrefixCache"` → 312/312。
- 既有失败（与本批无关）：`Composition.Tests` 1758/1759（`StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`，本机 Hub 凭据环境）；`NativeTui.Host.Tests` 194/195（`SlashCommandSourceTests.Load_GeneratedCatalog_ArgumentValuesFromEngineTruth`，既有目录漂移）。
- 第十一批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0。
- 未验证路径：未跑真机 `jcc.exe` 交互式工具调用全链路与完整 MockServer/E2E（与既有批次一致，交收尾批次补齐）。

<!-- 🤖 Auto Decision: ToolCallId 采用 `sealed record class` + `Empty`/`IsEmpty` + `From`/`Parse`/`TryParse`，与 ToolUseId 一致保留缺省 DTO 的空令牌语义；协议令牌可包含任意非空字符串（不强制 UUID/Guid），JSON 转换器默认 `HandleNull=false` 保持可空属性 null；替代方案为强制非空 struct 或直接改用 ToolUseId，前者会破坏既有 DTO 缺省构造与测试，后者混淆协议 tool_use id 与调用链 id 的语义故不取；验证：240 项目编译 + 44/44 JSON 契约 + 相关测试全绿。 -->
<!-- 🤖 Auto Decision: 内部容器 `CliEventConsumerState.ToolInputs` 改为 `Dictionary<ToolCallId, string?>`、`SessionControllerState.TurnToolCalls` 元组改为 `ToolCallId? CallId`；`ContentReplacementService` 的 `SeenIds`/`Replacements` 仍为 string 键（持久化/匹配表边界），在存取处显式 `.Value`/`From`；替代方案为把持久化表也改成 ToolCallId 会改变序列化契约并扩大本批范围故不取；验证：相关测试全绿。 -->
<!-- 🤖 Auto Decision: `ToolCallEntry.Id`、`ToolCallItemJson.Id` 等泛用 `Id` 字段与协议 DTO 字段本批保持 string，仅在边界转换，避免把通用 `Id` 误当 ToolCallId 同时改变线上格式；长尾泛用 `Id` 字段归入 TODO #10 统一评估；验证：全仓编译与相关测试通过。 -->

- 第十二批（SandboxId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 01:49.67`，退出码 0（日志 `.xxx/logs/build/20261224-211329-full.log`）。
- 第十二批相关测试（`--no-build`）：`Abs.Core.Tests` 1846/1846（含 `TypedIdJsonContractTests` 48/48，新增 SandboxId JSON 契约 4 条）；`Guard.Hooks.Tests` 703/703；`Guard.Security.Tests` 1541/1544（既有失败 `PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows` + 2 跳过）；`Hands.Shell.Tests` 552/552；`Hands.ToolHandlers.Tests` 851/851；`Mcp.Tests` 447/447；`Composition.Tests` 1758/1759（既有环境失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`）。
- 第十二批门禁：`Verify-StyleGate.py`、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` 无空白问题。
- 未验证路径：未跑真机沙箱创建/销毁/执行交互链路（与既有批次一致，交收尾批次补齐）。

<!-- 🤖 Auto Decision: SandboxId 采用 `sealed record class` 而非 struct，因为 `ISandboxManager.CurrentSandboxId`/`SandboxLifecycleActor.ActiveSandboxId` 以 null 表示无活动沙箱、`SandboxInfo.SandboxId` 为非空必填且既有值来自 GUID 截断令牌，和 ExecutionId 先例一致；空/空白在 `From/Parse` 与 JSON 转换器直接拒绝，避免 `Path.Combine` 生成空目录；替代方案为 struct + 空 sentinel 会使可空状态多一层且与 ExecutionId 不一致故不取；验证：240 项目编译 + 48/48 JSON 契约 + 沙箱相关测试通过。 -->
<!-- 🤖 Auto Decision: 沙箱内部并发索引 `_sandboxToProvider`/`_sandboxes`/`_jobObjects`/`_containerIds` 的键全部改为 `SandboxId`，不在内部回退字符串；替代方案为保留 string 键在入口转 `.Value` 会丢失强类型约束并制造二次转换，故不取；验证：相关编译与测试通过。 -->
- 第十三批（QueryId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 00:18.20`，退出码 0（日志 `.xxx/logs/build/20261224-212923-full.log`）。
- 第十三批相关测试（`--no-build`）：`Abs.Core.Tests`（全量，含 `TypedIdJsonContractTests` 52/52，新增 QueryId JSON 契约 4 条）→ 1850/1850；`Brain.Context.Tests` 1034/1034；`Brain.Other.Tests` 814/814；`Vault.Other.Tests` 408/408；`Host.Tests` 1591/1591；`NativeTui.Tests --filter "FullyQualifiedName~Query|FullyQualifiedName~BridgeClientTests|FullyQualifiedName~SimulatedEngineTests"` → 94/94。
- 既有失败（与本批无关）：`NativeTui.Host.Tests` 194/195（`SlashCommandSourceTests.Load_GeneratedCatalog_ArgumentValuesFromEngineTruth` 既有目录漂移）；`NativeTui.Tests` 全量 3443/3474，31 条失败全部集中在未修改的按键/转义序列解析测试（`KeyPressParserTests` / `RawStdinPumpTests` / `MouseParserTests` / `KittyProtocolParserTests`），QueryId/Bridge 相关过滤集 94/94 通过。
- 第十三批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 `jcc.exe` 交互式多查询/后台查询全链路（与既有批次一致，交收尾批次补齐）。

<!-- 🤖 Auto Decision: QueryId 采用 `sealed record class` + `Empty`/`IsEmpty` + `From`/`Parse`/`TryParse`/`New`，与 ExecutionId/ToolUseId/ToolCallId 的 UUID/协议型 ID 先例一致；`From(null/空白)` 归一化为 `QueryId.Empty` 以兼容既有 legacy transcript/可选 Bridge 字段，`Parse`/`TryParse` 仍把空白视为非法；可空字段保留 `QueryId?` 且 JSON 转换器默认 `HandleNull=false` 以保持 null 语义与裸字符串线上格式；替代方案为强制非空 struct 或在 From 抛异常，会破坏 legacy 路径与既有可选 DTO 缺省值故不取；验证：240 项目编译 + 52/52 JSON 契约 + 相关测试通过。 -->
<!-- 🤖 Auto Decision: NativeTui.Core 按架构约定保持零项目依赖，新增 Core 侧协议镜像类型 `NativeTui.Core.Bridge.QueryId`（同构 sealed record class + 裸字符串 JSON 转换器），宿主 `NativeTui.Host` 通过 GlobalUsings 别名 `QueryId = NativeTui.Core.Bridge.QueryId` 统一使用 Core 侧类型；替代方案为给 Core 添加对 abstractions 的项目引用会破坏渲染框架零依赖约束，共享同一源文件会在宿主产生同名类型冲突故不取；验证：NativeTui 双测试项目编译通过，Query/Bridge 过滤集 94/94 通过。 -->
<!-- 🤖 Auto Decision: `BridgeServeLoop._runs`、`EngineTurnClient._runs`、`BackgroundQuery`、`BridgeEventConsumer._queryId`、`InProcessEventConsumer._queryId`、`ReplShell` 前台/后台状态与 `ChatQueryScope`/`PerceptionSession`/`PerceptionLedger`/`TranscriptService` 内部字段全部改为 QueryId 强类型；感知缺省仍生成 12 位 GUID 片段以保持既有台账文件名格式，`PerceptionLedger` 入口拒绝空 QueryId；替代方案为保留内部 string 仅边界转换会丢失强类型约束故不取；验证：相关测试全绿。 -->

- 第十四批（RequestId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 00:16.95`，退出码 0（日志 `.xxx/logs/build/20261224-214812-full.log`）。
- 第十四批相关测试（`--no-build`）：`Abs.Core.Tests` 1854/1854（含 `TypedIdJsonContractTests` 56/56，新增 RequestId JSON 契约 4 条）；`AsyncLock.Tests` 546/546；`Brain.Other.Tests` 814/814；`Bridge.Tests` 639/639；`Mcp.Tests` 447/447；`NativeGui.Core.Tests` 438/438；`Host.Tests` 1591/1591；`Guard.Hooks.Tests` 703/703；`Agents.Tests` 781/781；`Hands.ToolHandlers.Tests` 851/851；`Hands.Api.Tests` 423/424（1 跳过）；`Infra.Services.Tests` 443/443；`Infra.Utils.Tests` 601/602（`ToolExecutionEntityRegistryTests.GetByToolName_ExcludesOtherToolNames` 全量并行偶发失败，与第十批同一已知 flake，隔离重跑通过）。
- 既有失败（与本批无关）：`Guard.Security.Tests` 1541/1544（`PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows` + 2 跳过，与既有批次一致）。
- 第十四批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 `jcc.exe` 交互式权限确认/Swarm 审批/Bridge 控制面全链路（与既有批次一致，交收尾批次补齐）。

<!-- 🤖 Auto Decision: RequestId 采用 `sealed record class` + `Empty`/`IsEmpty` + `From`/`Parse`/`TryParse`/`New`，与 ExecutionId/ToolUseId/ToolCallId/QueryId 的协议型 ID 先例一致；`From(null/空白)` 归一化为 `RequestId.Empty`，`Parse`/`TryParse` 仍判空白非法，`New()` 生成 32 位 GUID hex 兼容既有权限请求格式；可空字段保留 `RequestId?` 且 JSON 转换器默认 `HandleNull=false` 保持 null 语义与裸字符串线上格式；替代方案为强制非空 struct 或在 From 抛异常，会破坏既有 DTO 缺省值与 legacy 可选字段故不取；验证：240 项目编译 + 56/56 JSON 契约 + 相关测试通过。 -->
<!-- 🤖 Auto Decision: 权限/审批/Swarm/Bridge/SDK/编译队列/IPC/MCP 通知/NativeGui 代理 broker 内部字典键与字段全部改为 RequestId 强类型（`SwarmPermissionCallbackService`、`GlobalBuildQueue`、`BridgePermissionCallbacks`、`SandboxIpcClient`、`McpChannelNotificationHandler`、`PermissionPromptBroker` 等），线上 DTO/消息字段只在边界 `.Value` / `RequestId.From` 转换；替代方案为保留内部 string 键仅在入口转换，会丢失强类型约束并造成二次转换故不取；验证：相关编译与测试全绿。 -->
<!-- 🤖 Auto Decision: 保留既有语义化 ID 格式：`PlanModeManager.BuildPlanApprovalRequestId` 为 `plan_approval_<agentId>_<timestamp>`，`SandboxIpcClient` 为递增数字字符串，`ApiLoggingHandler` 为 8 位 GUID 片段，SDK 控制面以 `IsEmpty` 判定缺失请求 ID；`InteractiveHandler` 的 bridgeRequestId 改用 `RequestId.New()` 统一为 32 位 hex；替代方案为全部改 Guid 或统一加前缀会破坏既有匹配逻辑与测试故不取；验证：Plan/Bridge/SDK/Guard 相关测试通过。 -->

- 第十五批（ClientId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：240 个项目，用时 00:17.52`，退出码 0（日志 `.xxx/logs/build/20261224-220447-full.log`）。
- 第十五批相关测试（`--no-build`）：`Abs.Core.Tests` 1858/1858（含 `TypedIdJsonContractTests` 60/60，新增 ClientId JSON 契约 4 条）；`Host.Tests` 1591/1591；`Bridge.Tests` 639/639；`Mcp.Tests` 447/447（首轮全量偶发 `BuildConnectResponse_FullServerInfoAndCaps_ContainsAllInfo` 失败，隔离与全量重跑均通过）；`McpToolDispatch.Tests` 556/556；`NativeGui.Core.Tests` 438/438；`NativeGui.Host.Tests` 68/68；`Agents.Tests` 781/781；`Scheduling.Tests` 287/287；`Guard.Config.Tests` 1557/1557；`Guard.Hooks.Tests` 703/703。
- 既有失败（与本批无关）：`Guard.Security.Tests` 1541/1544（`PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows` + 2 跳过）；`Composition.Tests` 1758/1759（`StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`）。
- 第十五批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 `jcc.exe` 的 MCP OAuth/Bridge /clients 与 NativeGui `$events` 端到端交互（线上裸字符串格式已由 JSON 契约单测覆盖，全链路留待收尾批次）。

<!-- 🤖 Auto Decision: ClientId 采用 `sealed record class` + `Empty`/`IsEmpty` + `From`/`Parse`/`TryParse`/`New`，与 RequestId/QueryId 协议型 ID 先例一致；`From(null/空白)` 归一化为 `ClientId.Empty`，`Parse`/`TryParse` 判空白非法，`New()` 生成 32 位 GUID hex；JSON 转换器保持裸字符串且可空字段保留 null；替代方案为使用 readonly struct 或允许隐式 string 转换，前者丢失引用类型 null 语义、后者破坏强类型约束故不取；验证：240 项目编译 + 60/60 JSON 契约 + 相关测试通过。 -->
<!-- 🤖 Auto Decision: Bridge 连接、MCP 远程客户端、OAuth 配置、Agent MCP 管理器与 NativeGui 事件流统一使用同一 ClientId 类型；所有内部字典键（客户端注册表/会话映射/重连 CTS/工具规格缓存/事件通道）改为 `ClientId`，仅线上 DTO 与外部工具参数边界用 `.Value` / `ClientId.TryParse` 转换；既有生成格式保留：Bridge 8 位 GUID hex、NativeGui 36 位带连字符 GUID、MCP `agent-mcp-*`/`agent-ref-*`、OAuth 配置字符串均通过 `From` 显式构造；替代方案为各协议各建一个类型或只在入口转换，前者 API 膨胀后者丢失内部强类型约束故不取；验证：全仓编译与相关测试通过。 -->
<!-- 🤖 Auto Decision: MCP `IMcpToolRegistry.GetAllRemoteClientsAsync` / `IRemoteClientManager.GetAllClientsAsync` 的返回字典键从 `string` 改为 `ClientId`，并同步所有调用方与测试 mock；MCP 工具参数 `client_id` / `connection_name` 仍保留 string 作为模型输入边界，在处理器内 `ClientId.TryParse`/`From` 后进入强类型链路；替代方案为修改生成器把工具参数直接声明为 ClientId（缺 JSON 解析器约定）或维持返回 string 键（断链）故不取；验证：Mcp/McpToolDispatch/Composition/Host/Scheduling 测试通过。 -->

- 第十六批（BuildId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：240 个项目，用时 00:15.09`，退出码 0（日志 `.xxx/logs/build/20261224-221506-full.log`）。
- 第十六批相关测试（`--no-build`）：`Abs.Core.Tests` 1862/1862（含 `TypedIdJsonContractTests` 64/64，新增 BuildId JSON 契约 4 条）；`Hands.ToolHandlers.Tests` 851/851；`Guard.Hooks.Tests` 703/703。
- 既有失败（与本批无关）：`Composition.Tests` 1758/1759（`StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`，与第十五批一致）。
- 第十六批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 `jcc.exe` 的 build_output / build_cancel / shell 编译拦截端到端交互（线上裸字符串格式已由 JSON 契约单测覆盖，全链路留待收尾批次）。

<!-- 🤖 Auto Decision: BuildId 采用 `readonly record struct` + `BuildIdJsonConverter`（null/空串归一化为 Empty，JSON 裸字符串，HandleNull=true），与 TaskId/SessionId 等字符串/数值型 ID 先例一致；替代方案为 sealed record class，因编译队列 ID 是短自增字符串 `b-{counter:D4}` 且字典键/比较频繁，值类型零分配且默认 Ordinal 等值即可故不取；验证：240 项目编译 + 64/64 JSON 契约 + 相关测试通过。 -->
<!-- 🤖 Auto Decision: `IBuildQueueService.SubmitAsync` 返回 `Task<BuildId>`，`WaitAsync`/`CancelAsync`/`GetBuild`/`GetOutputRange` 参数、`BuildQueueEntry`/`BuildQueueResult`/`BuildQueueStatus` 属性及内部容器（`BuildQueueEntryStore` 字典、`BuildQueueService._inflight`、`BuildQueueRouter._cancelSources`、`CancelCmd`）全部改为 BuildId；MCP 工具参数 `build_id` 仍保留 string 作为模型输入边界，在 `BuildOutputToolHandlers` 校验后 `BuildId.From` 进入强类型链路，诊断明细 `.Value` 输出；替代方案为改 MCP 参数类型（生成器仅支持 string）或保留内部 string 键（断链）故不取；验证：全仓编译与相关测试通过。 -->
<!-- 🤖 Auto Decision: `BuildQueueBase.NextBuildId()` 继续生成 `b-{counter:D4}` 格式并通过 `BuildId.From` 包装，`TryGetInflight` 以 `BuildId.Empty`/`IsEmpty` 判定缺失，`RemoveInflight` 以 record struct `==` 取代原 `StringComparison.Ordinal`；替代方案为改变 ID 格式或保留 `string.IsNullOrEmpty` 兼容分支会削弱强类型语义故不取；验证：BuildQueueService/Router/ShellBuildIntercept 相关测试 851/851 通过。 -->

- 第十七批（WorkflowId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：240 个项目，用时 01:26.04`，退出码 0（日志 `.xxx/logs/build/20261224-222109-full.log`）。
- 第十七批相关测试（`--no-build`）：`Abs.Core.Tests` 1866/1866（含 `TypedIdJsonContractTests` 68/68，新增 WorkflowId JSON 契约 4 条）；`Scheduling.Tests` 287/287；`Composition.Tests` 1758/1759（既有环境失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`，与前批一致）。
- 第十七批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 `jcc.exe` 的 `/workflows run|status` 与断点续跑端到端交互（JSON 快照裸字符串格式已由 JSON 契约单测覆盖，全链路留待收尾批次）。

<!-- 🤖 Auto Decision: 调度域新增 `JoinCode.Abstractions.Ids.WorkflowId`（readonly record struct + JSON 裸字符串转换器，null/空串归一化 Empty）；与 `JoinCode.Tools.Gh.Api.WorkflowId`（GitHub Actions 数值型 long 强类型）同名但语义不同，保留 GH 既有数值类型不动，仅在调度域/工作流命令域使用新类型；替代方案为复用 GH 数值 WorkflowId 或改名为 SchedulingWorkflowId，前者语义冲突（调度 ID 是 `wf-*`/`父:步骤` 字符串）、后者偏离统一 ID 命名，故不取；验证：240 项目编译 + 68/68 JSON 契约 + Scheduling.Tests 287/287 通过。 -->
<!-- 🤖 Auto Decision: `IWorkflowStateStore`、`WorkflowSnapshot`、`WorkflowStateActor` 命令、`WorkflowDefinition`/`WorkflowResult`/`WorkflowStatus`、`IWorkflowTaskExecutor`、`IWorkflowProgressSink`、`WorkflowTaskExecutor._activeWorkflows` 字典键全部改为 WorkflowId；`WorkflowsCommand` CLI 参数仍为 string 边界，空白校验后 `WorkflowId.From` 进入执行器；`WorkflowStateStore` 保留 `ArgumentException.ThrowIfNullOrEmpty(workflowId.Value)` 校验语义与 `workflow_{id}.state.json` 文件名格式；替代方案为保留内部 string 仅边界转换会丢失强类型约束故不取；验证：全仓编译与 Scheduling/Composition 测试通过。 -->
<!-- 🤖 Auto Decision: `WorkflowTaskExecutor` 子工作流 ID 继续按 `{parentWorkflowId}:{stepId}` 语义生成并通过 `WorkflowId.From` 包装；测试 helper 默认参数改为 `WorkflowId? = null` 避免 string 默认值无法隐式转换，测试内全部显式 `WorkflowId.From` 构造；替代方案为给 WorkflowId 加隐式 string 转换或保留测试裸字符串，前者破坏强类型约束、后者制造编译噪音故不取；验证：Scheduling.Tests 287/287、Composition.Tests 相关用例通过。 -->

- 第十八批（SpanId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：240 个项目，用时 00:16.02`，退出码 0（日志 `.xxx/logs/build/20261224-222845-full.log`）。
- 第十八批相关测试（`--no-build`）：`Abs.Core.Tests` 1870/1870（含 `TypedIdJsonContractTests` 72/72，新增 SpanId JSON 契约 4 条）；`Infra.Services.Tests` 443/443；`Infra.Utils.Tests` 602/602；`McpToolDispatch.Tests` 556/556；`Hands.Shell.Tests` 552/552。
- 第十八批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 `jcc.exe` 遥测导出/日志 Scope/工具追踪 JSONL 端到端交互（JSON 裸字符串格式已由 JSON 契约单测与 ToolTrace/Telemetry 单测覆盖，全链路留待收尾批次）。

<!-- 🤖 Auto Decision: `SpanId` 采用 `sealed record class` + `SpanIdJsonConverter`（协议型 W3C 16 位十六进制或外部令牌，null/空白归一化 Empty，JSON 裸字符串，null 由引用类型框架保持，New() 生成 16 位 hex），与 ToolCallId/ToolUseId 协议型 ID 先例一致；替代方案为 readonly record struct 因需在 `ToolTraceRecord`/`TelemetrySpanData`/`ToolExecutionEntity` 中表达缺省 null 且自身是协议引用型令牌，值类型无法区分 null 与 Empty 故不取；验证：240 项目编译 + 72/72 JSON 契约 + Infra/Mcp/Hands 相关测试通过。 -->
<!-- 🤖 Auto Decision: 遥测契约 `ITelemetrySpan.SpanId`/`ParentSpanId`、`TelemetrySpanData`、`NoOpTelemetrySpan`、`TelemetrySpan`、`TelemetryService._activeSpans` 键全部改为 SpanId/SpanId?；工具执行实体基类与工厂、系统执行器构造参数、ToolTraceRecorder 字段与 ToolTraceRecord 属性、LogScopeState 参数同步改强类型；LogScopeState 内部仍以 `.Value` 字符串存储供 ILogger Scope 渲染，保持日志输出格式不变（`SpanId=...`）；替代方案为仅改遥测接口保留实体 string 会导致交叉赋值/转换噪音，故不取；验证：Infra.Services 443/443、Infra.Utils 602/602、Hands.Shell 552/552 通过。 -->
<!-- 🤖 Auto Decision: `TelemetrySpan.ParentSpanId` 与 `TelemetrySpanData.ParentSpanId` 继续由 `Activity.ParentSpanId.ToString()` 通过 `SpanId.From` 包装，保持既有零值字符串行为不改变；测试中的外部令牌（`span_abc123` 等）全部以 `SpanId.From` 构造，空值断言仍为 null（引用类型可空）；替代方案为将无父跨度归一化为 null 会改变既有 `ParentSpanId` 输出语义故不取；验证：TelemetrySpanTests/TelemetryServiceTests/LoggingScopeMiddlewareTests/ToolExecutionEntity* tests 均通过。 -->

- 第十九批（EnvironmentId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：240 个项目，用时 01:36.68`，退出码 0（日志 `.xxx/logs/build/20261224-223450-full.log`）。
- 第十九批相关测试（`--no-build`）：`Abs.Core.Tests` 1874/1874（含 `TypedIdJsonContractTests` 76/76，新增 EnvironmentId JSON 契约 4 条）；`Bridge.Tests` 639/639。
- 第十九批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 `jcc.exe bridge` 环境注册/轮询/重连端到端交互（JSON 裸字符串格式与 BridgePointer 往返已由 JSON 契约与 Bridge 单测覆盖，全链路留待收尾批次）。

<!-- 🤖 Auto Decision: `EnvironmentId` 采用 `sealed record class` + `EnvironmentIdJsonConverter`（服务端下发的协议型标识，null/空白归一化 Empty，JSON 裸字符串，null 按引用类型保持，New() 生成 32 位 GUID hex）；为让 `Abstractions.Primitives`（BridgeConfig）使用该类型，在其 `GlobalUsings.cs` 增加 `global using JoinCode.Abstractions.Ids;`（该工程已引用 Abstractions.Primitives.Shared，无新增依赖）；替代方案为 EnvironmentId 留在 Bridge 工程仅内部强类型会使低层 BridgeConfig 无法同步，故不取；验证：240 项目编译 + 76/76 JSON 契约 + Bridge.Tests 639/639 通过。 -->
<!-- 🤖 Auto Decision: Bridge 环境全链路统一为 EnvironmentId——`BridgeApiClient`/`BridgeSessionApi`/`BridgeWorkPollLoop`/`BridgeWorkApiClient`/`BridgeStatusUtil`/`IBridgeLogger` 接口与实现、`BridgeHandle`/`V1BridgeHandle`/`V2BridgeHandle`、`BridgeCoreParams.CreateSession` 首参、`BridgeMainTypes.ReconnectSession` 首参、`BridgeConfig`/`BridgeEnvironmentRegistration`/`BridgePointer`/`BridgeSessionInfo`/`BridgeInitState`/`BridgeSessionLookup`、`BridgeRunContext.ReuseEnvironmentId`/`HandleWorkContext.EnvironmentId`/`ShutdownContext.EnvironmentId`/`V1BridgeInitContext.EnvironmentId`/`PriorSessionEnvId` 及 DTO/请求体属性、`GetBridgeSessionEnvironmentIdAsync` 返回值全部改强类型；指针与工作上下文空值回退使用 `EnvironmentId.Empty`；替代方案为仅改客户端签名保留 DTO string 会在序列化边界反复转换并丢失编译期约束，故不取；验证：Bridge.Tests 639/639、全仓编译通过。 -->
<!-- 🤖 Auto Decision: `BridgeApiClient` 的既有参数校验保留：`ArgumentNullException.ThrowIfNull(environmentId)` + `ArgumentException.ThrowIfNullOrWhiteSpace(environmentId.Value)` + `BridgeApiErrors.ValidateBridgeId(environmentId.Value)`，以保持原 string 入参对 null/空白/非法字符的异常语义与正则 `^[a-zA-Z0-9_-]+$` 校验；`BridgeSessionLookup` 转换按 `envId is null ? null : EnvironmentId.From(envId)` 保留 null 与非 null 区分；验证：Bridge.Tests 639/639（含 BridgePointer/BridgeStatusUtil/BridgeFaultInjection/BridgeResumeAndToken 等）通过。 -->

- 第二十批（SceneId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：240 个项目，用时 00:14.63`，退出码 0（日志 `.xxx/logs/build/20261224-224148-full.log`）。
- 第二十批相关测试（`--no-build`）：`Abs.Core.Tests` 1878/1878（含 `TypedIdJsonContractTests` 80/80，新增 SceneId JSON 契约 4 条）；`Hands.Tests` 421/421（含桌面场景捕获/检测/缩放/状态存取/单测/E2E/Token 预算测试）。
- 第二十批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 `jcc.exe` 桌面场景 look/detect/zoom/click/status 交互与 CLI media 场景状态文件端到端读写（JSON 裸字符串与状态存取往返已由契约及 Hands 单测覆盖，全链路留待收尾批次）。

<!-- 🤖 Auto Decision: SceneId 采用 `readonly record struct` + `SceneIdJsonConverter`（null/空白归一化 Empty，JSON 裸字符串，HandleNull=true），因场景标识是由系统生成的短名称型字符串（sc_{timestamp}、sc_calc、e2e_*）且作为字典键/可空值频繁传递，与 BuildId/TaskId 等字符串名称型先例一致；替代方案为 sealed record class，会丢失默认值零分配且无 null 必要语义故不取；验证：240 项目编译 + 80/80 JSON 契约 + Hands.Tests 421/421 通过。 -->
<!-- 🤖 Auto Decision: 桌面场景抽象与实现（IDesktopSceneCaptureService/DetectService/StateStore/ZoomService、DesktopSceneResultDtos、DesktopSceneState、CLI media 的 SceneState）全部统一使用 SceneId；四个桌面场景 MCP 工具处理器与 DesktopSceneLookToolHandlers 的 `[McpToolParameter]` 入参继续保留 string 作为模型输入边界（工具生成器仅支持基础类型），方法内 `SceneId.From` 后进入强类型链路并在结果 DTO 输出 SceneId；替代方案为改工具参数类型会破坏 MCP 参数生成契约，保留内部 string 则丢失强类型约束故不取；验证：Hands.Tests 421/421 通过。 -->
<!-- 🤖 Auto Decision: `DesktopSceneStateStore` 的路径拼接与文件名仍使用 `.Value`，存在性校验改为 `ArgumentException.ThrowIfNullOrWhiteSpace(sceneId.Value)`（struct 无 null 语义，原 ArgumentNullException 分支由 Empty 值触发 ArgumentException 覆盖），可空缓存键保持 `SceneId`/`SceneId.Empty`；替代方案为在 From 抛异常会破坏既有空场景 ID 的缺省 DTO 与测试构造，故不取；验证：DesktopSceneStateStoreTests 与全量编译通过。 -->

- 第二十一批（MessageId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：240 个项目，用时 00:13.88`，退出码 0（日志 `.xxx/logs/build/20261224-225104-full.log`）。
- 第二十一批相关测试（`--no-build`）：`Abs.Core.Tests` 1882/1882（含 `TypedIdJsonContractTests` 84/84，新增 MessageId JSON 契约 4 条）；`Agents.Tests` 781/781；`Llm.Tests` 633/633；`Bridge.Tests` 639/639；`Guard.Hooks.Tests` 703/703；`Guard.Config.Tests` 1557/1557；`AsyncLock.Tests` 546/546；`Host.Tests` 1591/1591（首次与其它测试并行全量出现 `CliEventConsumerSystemNoticeTests.OnSystemNotice_AgentMode_EmptyMessage_NoOutput` 单条偶发失败，隔离单测与随后全量重跑均通过）；`Composition.Tests` 1758/1759（既有环境失败 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`）。
- 第二十一批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 `jcc.exe` 飞书/QQ Bot 发消息回执、Bridge 对等消息收发与团队聊天室持久化端到端交互（JSON 裸字符串与 Bridge 序列化往返已由契约及 Bridge/Agents 单测覆盖，全链路留待收尾批次）。

<!-- 🤖 Auto Decision: MessageId 采用 `sealed record class` + `MessageIdJsonConverter`（协议型不透明令牌，null/空白归一化 Empty，JSON 裸字符串，null 按引用类型保持，New() 生成 32 位 GUID hex），因消息标识涵盖 GUID hex、`msg_*`/`mail_*` 名称与 Feishu/Anthropic 协议令牌且多处可空（Bot DTO/抽象返回值），与 ToolUseId/SpanId 协议型先例一致；替代方案为 readonly record struct 会丢失可空语义并需大量 Empty 哨兵故不取；验证：240 项目编译 + 84/84 JSON 契约 + Agents/Llm/Bridge 等测试全绿。 -->
<!-- 🤖 Auto Decision: 团队聊天室/邮箱/权限上下文全链路统一消息标识为 MessageId：`ChatRoomState.Messages` 字典键、`ReplaceMessage`、`TeamMessage.MessageId`、`CoordinatorMessage.MessageId`、`ITeamManager.RevokeMessageAsync`、`TeammateMailboxService.MarkAsReadAsync`、`MailboxActor.MarkAsReadCmd` 与 `MessageDedupTracker` 去重集合全部改为 MessageId；`PermissionContext/PermissionToolCall/PermissionLogContext.MessageId` 同步改强类型，日志 Scope 渲染直接传对象保持输出；替代方案为保留内部 string 键仅边界转换会丢失强类型约束并产生二次转换故不取；验证：Agents 781/781、Guard.Hooks 703/703、Guard.Config 1557/1557 通过。 -->
<!-- 🤖 Auto Decision: Bridge 消息基类 `BridgeMessage.Id` 与 `EchoMessage.OriginalMessageId` 改为 MessageId（JSON 属性 `id`/`original_message_id` 仍裸字符串），`IMessageRouter.ProcessMessageAsync` 的提取委托改为 `Func<string, MessageId?>`，`StringMessageRouter` 仅在去重集合边界 `.Value`，`PlatformBotAdapterBase.SendAsync`/`ExtractMessageId` 返回 `MessageId?`、Feishu DTO `MessageId?` 与 QQ 响应 `Id` 同步改 MessageId?；Anthropic 流式状态与 metadata 辅助方法同步使用 MessageId 并在 `JsonElementHelper.FromString` 边界 `.Value`；替代方案为保留 Bridge/平台接口 string 会在协议边界丢失类型约束故不取；验证：Bridge 639/639、Llm 633/633、AsyncLock 546/546、Host 1591/1591 通过。 -->

- 第二十二批（ChunkId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：240 个项目，用时 00:13.08`，退出码 0（日志 `.xxx/logs/build/20261224-230610-full.log`）。
- 第二十二批相关测试（`--no-build`）：`Abs.Core.Tests` 1886/1886（含 `TypedIdJsonContractTests` 88/88，新增 ChunkId JSON 契约 4 条）；`Abs.Hands.Tests` 65/65；`CodeIndex.Tests` 801/801；`McpToolDispatch.Tests` 556/556。
- 第二十二批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 `jcc.exe` code_index 工具端到端索引/重建与嵌入磁盘缓存落盘（JSON 裸字符串、二进制/LSM 往返已由 Contract/CodeIndex 单测覆盖，全链路留待收尾批次）。

<!-- 🤖 Auto Decision: ChunkId 采用 `readonly record struct` + `ChunkIdJsonConverter`（HandleNull=true，null/空白归一化 Empty，JSON 裸字符串；Value 用 backing field 兼容 default 实例，实现 `IComparable<ChunkId>` 按 Ordinal 维持字符串排序语义），因块标识是 hash(filePath|fqn|contentHash) 或 `symbol:{fqn}` 名称型字符串，与 BuildId/SceneId 字符串名称型先例一致；替代方案为 sealed record class 会增加空引用处理与字典分配且无 null 语义必要，不实现 IComparable 会让既有 Order() 运行时失败故必须实现；验证：240 项目编译 + 88/88 JSON 契约 + CodeIndex/Abs.Hands/McpToolDispatch 全绿。 -->
<!-- 🤖 Auto Decision: 代码索引全链路统一 ChunkId：`ChunkInfo/ChunkSearchResult/ChunkMetadata/ParentDocument` 属性、`IParentDocumentStore.Get/Remove`、`IEmbeddingPersistence.PersistChunkAsync/DeleteChunkAsync`、`EmbeddingSnapshot.Chunks` 元组、`EmbeddingIndex`/`InMemoryParentDocumentStore` 的 ImmutableHamT/ImmutableHashSet 键与值、LSM 键编码/二进制读写及三个 chunk 提取器与注入结果全部改为 ChunkId；仅在 ANN 接口（IAnnSearch/GraphPersistence 的 string 字典）与 LSM UTF8 key 边界 `.Value`，空值校验由 null 检查改为 `ArgumentException.ThrowIfNullOrWhiteSpace(chunkId.Value)` 并将 `Get_NullChunkId_Throws` 测试转为 `Get_EmptyChunkId_Throws`；替代方案为保留字典 string 键仅 DTO 包装会失去内部强类型约束故不取；验证：CodeIndex 801/801、Abs.Hands 65/65 通过。 -->


- 第二十三批（HookId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：240 个项目，用时 00:18.82`，退出码 0（日志 `.xxx/logs/build/20261224-231303-full.log`）。
- 第二十三批相关测试（`--no-build`）：`Abs.Core.Tests` 1890/1890（含 `TypedIdJsonContractTests` 92/92，新增 HookId JSON 契约 4 条）；`Guard.Hooks.Tests` 703/703；`Guard.Config.Tests` 1557/1557；`MockServer.E2E.Tests` 过滤 `HookEventCaptureTests` 8/8；`Host.Tests` 1591/1591（首次与其它测试并行出现 `TerminalHelperGateRoutingTests.WriteRaw_DuringGate_RoutesToRingNotOriginalWriter` 单条偶发失败，隔离重跑全量通过）。
- 第二十三批门禁：修正 `Verify-StyleGate.py` 的 `PRAGMA_RE` 行首空白匹配（`^[ \t]*` 替代 `^\s*`，避免匹配跨越换行导致既有 `DeadCodeRule.cs` 注释豁免行号错位误报），并为 `Verify-NoWarnCentralized.py`、`Verify-BuildCoverage.py` 的 `SKIP_DIRS` 补 `.jcc`（既有忽略目录中的 agent worktrees 不再被误扫）；`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 `jcc.exe` 会话钩子/SDK hook 事件流端到端交互；`MockServer.E2E.Tests` 全量运行超时已停止，仅完成 `HookEventCaptureTests` 8/8 过滤集（全链路留待收尾批次）。

<!-- 🤖 Auto Decision: HookId 采用 `sealed record class` + `HookIdJsonConverter`（协议型标识，既有格式含 32 位 GUID hex 与 `function-hook-{guid}` 名称、测试固定名；`From(null/空白)` 归一化 Empty，`Parse`/`TryParse` 判空白非法，`New()` 生成 32 位 GUID hex，JSON 裸字符串且非字符串抛 JsonException），与 MessageId/SpanId 协议型先例一致；替代方案为 readonly record struct 在事件/消息上下文中需要 Empty 哨兵且与同批消息型 ID 风格不一致故不取；验证：240 项目编译 + 92/92 JSON 契约 + 相关测试通过。 -->
<!-- 🤖 Auto Decision: 钩子全链路统一 HookId：`FunctionHook.Id`、`HookExecutionEvent.HookId`、`ISessionHookManager.AddFunctionHookAsync` 返回值/`RemoveFunctionHookAsync` 参数、`SessionHookManager`（生成 `function-hook-{Guid.NewGuid():N}`）、`HookEventBroadcaster` 的 BroadcastStarted/Progress/HookProgressReporter/BroadcastContext、`HookOrchestrator`（`HookId.New()`）、`AsyncHookRegistry.PendingAsyncHook.HookId`、`IEventConsumer.OnHookStarted/Progress/Response`、`CliEventConsumer` 与 `SdkMessage` 的 SdkHook*Message.HookId/Create 参数全部改为 HookId；`FunctionHookExecutor` 仅在既有显示用 hookName 参数边界传 `hook.Id.ToString()`；替代方案为保留事件消费者/SDK 消息 string 接口会在输出链路断链并丢失强类型约束故不取；验证：Guard.Hooks/Guard.Config/Host 与 MockServer 钩子事件测试通过。 -->
<!-- 🤖 Auto Decision: 同步适配测试：`HookCommandTests`/`HookAsyncRegistryLoggingTests` 使用 `HookId.From`，`SessionHookManagerTest` 改 `id1.Value.Should().StartWith("function-hook-")`，`HookOrchestratorTests` 仅把钩子相关 mock 改为 `It.IsAny<HookId>()` 并保留 `ITrustFolderManager.IsTrusted(string)` 的 string 参数，`HookEventCaptureTests` 使用 `HookId.From` 并为 `MockServer.E2E.Tests` GlobalUsings 增加 `JoinCode.Abstractions.Ids`；替代方案为给 HookId 加隐式 string 转换会破坏强类型约束故不取；验证：Abs.Core/Guard.Hooks/Guard.Config/Host 与 HookEventCaptureTests 全部通过。 -->


- 第二十四批（TraceId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：240 个项目，用时 00:13.97`，退出码 0（日志 `.xxx/logs/build/20261224-233039-full.log`）。
- 第二十四批相关测试（`--no-build`）：`Abs.Core.Tests` 1894/1894（含 `TypedIdJsonContractTests` 96/96，新增 TraceId JSON 契约 4 条）；`Brain.Context.Tests` 1034/1034；`Infra.Services.Tests` 443/443；`Infra.Utils.Tests` 602/602；`Vault.Other.Tests` 408/408。
- 第二十四批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 `jcc.exe` 遥测导出/诊断日志/工具追踪 JSONL 端到端交互（JSON 裸字符串、LogScope 渲染与诊断追踪链往返已由契约与 Infra/Brain 单测覆盖，全链路留待收尾批次）。

<!-- 🤖 Auto Decision: TraceId 采用 `sealed record class` + `TraceIdJsonConverter`（协议型标识，既有值含 W3C 32 位十六进制、测试令牌与内部 12 位诊断追踪片段；`From(null/空白)` 归一化 Empty，`Parse`/`TryParse` 判空白非法，`New()` 生成 32 位十六进制，JSON 裸字符串且非字符串抛 JsonException，可空字段保留 null），与 SpanId 协议型先例一致；替代方案为 readonly record struct 无法区分 Entity.TraceId 的 null（无 Activity）与 Empty 语义故不取；验证：240 项目编译 + 96/96 JSON 契约 + 相关测试通过。 -->
<!-- 🤖 Auto Decision: 遥测/诊断/实体链路统一 TraceId：`Entity.TraceId`（TraceId?）、`ITelemetryService.TraceId`、`TelemetrySpanData.TraceId`、`NoOpTelemetrySpan`/`TelemetrySpan`/`FakeTelemetryService` 实现、`ToolTraceRecord.TraceId` 与 `ToolTraceRecorder._traceId`、`LogScopeState` 构造参数、`LogScope`/`LoggingScopeMiddleware` 的 Activity 边界 `TraceId.From(activity.TraceId.ToString())`、`DiagnosticLogEntry.TraceId`/`DiagnosticLogEntryDto.Trace`、`JournalEntry.TraceId`/`LoopAnomalyRecord.TraceId`/`TraceChain` 全部改强类型；Activity 输出与日志结构化值仅在需要 string 的边界 `.Value` 或 `TraceId.From` 转换，`TraceChain` 序列化保持逗号拼接；替代方案为保留日志 DTO/诊断字段 string 会在内部链路断链故不取；验证：Infra/Brain/Vault/Abs.Core 测试与全仓编译通过。 -->
<!-- 🤖 Auto Decision: `TraceId.New()` 统一生成 32 位 GUID hex（对齐 W3C TraceId 形状），但既有内部诊断追踪片段（`DiagnosticLogRecorder`/`LoopDiagnosticJournal`）保留 `TraceId.From(Guid.NewGuid().ToString("N")[..12])` 以维持现有 12 位日志格式与测试断言，`ToolTraceRecorder` 保留 16 位 fallback 以维持工具追踪格式；替代方案为全部改用 32 位会改变既有诊断 JSONL 输出与长度断言故不取；验证：`LoopDiagnosticJournalTests` 与 `Infra.Utils.Tests` 通过。 -->


- 第二十五批（subagentId 复用 AgentId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：240 个项目，用时 01:57.52`，退出码 0（日志 `.xxx/logs/build/20261224-233453-full.log`）。
- 第二十五批相关测试（`--no-build`）：`Host.Tests` 1591/1591；`NativeTui.Host.Tests` 过滤 `InProcessEventConsumerTests` 23/23（全量 194/195，唯一失败 `SlashCommandSourceTests.Load_GeneratedCatalog_ArgumentValuesFromEngineTruth` 为既有命令目录生成物环境测试，与子代理事件链路无关）。
- 第二十五批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 TUI/Engine 子代理事件流端到端交互；Bridge JSON 序列化与 Engine/NativeTui 事件映射由契约与 Host/NativeTui.Host 单测覆盖。

<!-- 🤖 Auto Decision: `subagentId` 语义即 `ChatStreamEvent.AgentId`（SessionController 路由处原样传 `agentId.Value`），复用 `AgentId` 而非新建 `SubAgentId`；`IEventConsumer.OnSubagentStarted/OnSubagentToolUse/OnSubagentFinished`、`CliEventConsumer`、`BridgeEventConsumer` 对应实现及 Engine `BridgeProtocol.SubagentStarted/ToolUse/Finished` 全部改 `AgentId`，`SessionController.Processing` 直接传 `agentId` 不再拆 `.Value`；替代方案为新建结构相同的 SubAgentId 会增加无意义类型并割裂 Agent 身份故不取；验证：240 项目编译 + Host 1591/1591 + NativeTui.Host 子代理事件测试通过。 -->
<!-- 🤖 Auto Decision: NativeTui 协议镜像 `BridgeEvent` 不改（其 mirror 侧仍以 string 承载 TaskId/SubagentId 等字段且不引用主仓 IDs 程序集），`InProcessEventConsumer` 在写 NativeTui 内存事件边界显式 `.Value` 转字符串；JSON 协议仍为裸字符串且 native_tui 反序列化兼容；替代方案为给 NativeTui.Core 引入 IDs 依赖改造镜像类型超出本批范围故不取；验证：Host Bridge JSON 契约测试与 NativeTui.Host InProcessEventConsumerTests 通过。 -->
<!-- 🤖 Auto Decision: 测试适配：`BridgeEventConsumerTests`/`BridgeJsonContractTests`/`InProcessEventConsumerTests` 调用点传 `AgentId.From("agent-1")`，`SessionControllerSubagentEventTests` 的 fake 记录元组改为 `AgentId SubagentId` 并用 `AgentId.From` 断言，`SubagentSelftest` 记录元组改 `AgentId`；替代方案为保留测试 string 重载或隐式转换会削弱强类型约束故不取；验证：相关测试全绿。 -->


- 第二十六批（WorkId）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：240 个项目，用时 00:13.04`，退出码 0（日志 `.xxx/logs/build/20261224-234312-full.log`）。
- 第二十六批相关测试（`--no-build`）：`Abs.Core.Tests` 1898/1898（含 `TypedIdJsonContractTests` 100/100，新增 WorkId JSON 契约 4 条）；`Bridge.Tests` 639/639。
- 第二十六批门禁：`Verify-StyleGate.py`（0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0。
- 未验证路径：未跑真机 Bridge 工作轮询 HTTP 端到端交互（Ack/Stop/Heartbeat 路径拼接与校验、JSON work_id 裸字符串由契约与 Bridge 单测覆盖）。

<!-- 🤖 Auto Decision: WorkId 采用 `sealed record class` + `WorkIdJsonConverter`（Bridge 协议工作项标识，值含 `work-001` 及外部服务生成 token；`From(null/空白)` 归一化 Empty，`Parse`/`TryParse` 判空白非法，`New()` 生成 32 位 GUID hex，JSON 裸字符串且非字符串抛 JsonException），可空 `CurrentWorkId` 保留 null；替代方案为 readonly record struct 无法区分未分配 null 与 Empty 且与同批协议 ID 风格不一致故不取；验证：240 项目编译 + 100/100 JSON 契约 + Bridge 测试通过。 -->
<!-- 🤖 Auto Decision: Bridge 工作链路统一 WorkId：`BridgeWorkItem.WorkId`（JSON work_id 裸字符串）、`BridgeApiClient.AcknowledgeWorkAsync/StopWorkAsync/HeartbeatWorkAsync` 参数与 URL 边界 `.Value`/校验、`BridgeFaultInjection`、`BridgeWorkPollLoopState/CurrentWorkId`（WorkId?）、`BridgeWorkPollLoop` 内部工作状态、`BridgeSessionState/Registry/GetAllWorkIds`、`BridgeWorkCompletionTracker`（ImmutableHamT<WorkId,byte>）、`BridgeWorkApiClient`、`HandleWorkContext.StopWorkAsync` 委托全部改 WorkId；`BridgeWorkHandler`/中间件/监控仅传递不再拆字符串；替代方案为保留 API 边界 string 会导致内部链路反复转换断链故不取；验证：Bridge.Tests 639/639 通过。 -->
<!-- 🤖 Auto Decision: 测试适配：`BridgeSessionTrackerTests` 的 CreateState/RegisterSession 参数、WorkCompletion.Mark/IsCompleted 调用与 GetAllWorkIds 断言全部使用 `WorkId.From(...)`（含循环内插值 `$"work-{i}"` 包 `WorkId.From`），`BridgeWorkItemTests` 的 WorkId 字段改 `WorkId.From`；替代方案为给 WorkId 增加隐式 string 转换会削弱强类型约束故不取；验证：Bridge.Tests 与 Abs.Core 契约测试全绿。 -->

- 第二十七批（子代理启动事件改传 Agent 身份对象）：`IEventConsumer.OnSubagentStarted(AgentId subagentId, string agentType, string description, string? role)` 改为 `OnSubagentStarted(AgentCoreIdentity agent, string description)`，`AgentCoreIdentity`（AgentIdentity.cs：AgentId + DisplayName + Role + Variant）此前仅被 ToIdentity() 定义却无人使用；`SessionController.RouteSubagentEvent` 从 `ChatStreamEvent` 组装身份对象（`AgentRoleExtensions.FromValue(evt.AgentRole)`），`BridgeEventConsumer`/`InProcessEventConsumer` 在桥接边界拆回 wire 字段（`BridgeProtocol.SubagentStarted` JSON 契约不变），`CliEventConsumer` 与两处 fake 消费方同步；`NativeTui.Host` 与 `NativeTui.Host.Tests` 补 `global using JoinCode.Abstractions.Models.Agent`。全仓编译 240 个项目 exit 0；`Host.Tests` 1591/1591；`NativeTui.Host.Tests` 过滤 `InProcessEventConsumerTests` 23/23。门禁 `Verify-StyleGate.py`、`Verify-DocMetadata.py --check-index`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py`、`git diff --check` 均通过。
- 未验证路径：未跑真机 TUI 子代理分组显示（事件字段映射与 JSON 契约由 Host / NativeTui.Host 单测覆盖）。

<!-- 🤖 Auto Decision: 子代理启动回调用 `AgentCoreIdentity` 身份对象替代 `AgentId + agentType + description + role` 四个散参 —— `IEventConsumer.OnSubagentStarted(AgentCoreIdentity agent, string description)`；`AgentCoreIdentity`（AgentId/DisplayName/Role/Variant）正是为「类间传递 Agent 身份、替代独立参数」而建却一直闲置；role 字符串经 `AgentRoleExtensions.FromValue` 回枚举（生产发射侧均由 `AgentRole.ToValue()` 产生，可逆）；未知 role 字符串（测试 "researcher"）解析为 null 属预期；桥协议 `BridgeProtocol.SubagentStarted(AgentId, string AgentType, string Description)` 与 NativeTui 镜像 `BridgeEvent.SubagentStarted` 保持扁平 wire 字段（JSON 契约锁定），仅在两消费者边界把身份对象摊平；替代方案为把 `AgentCoreIdentity` 塞进 wire record 会改 JSON 形状且 native_tui 镜像不引用主仓 IDs 故不取；验证：全仓编译 + Host.Tests 1591/1591 + NativeTui.Host InProcessEventConsumerTests 23/23 + 全门禁通过。 -->

<!-- 🤖 Auto Decision: CI 修复——补齐 SessionId 强类型化在 `abstractions_primitives_tools_tests` 的 3 个测试文件（CliAuthorizationBrokerTests / CliToolAuthorizationTests / CliToolPolicyTrustTests）共 9 处裸 string 与 SessionId? 断言，统一改 `SessionId.From(...)`；根因是本地 `Build-AllDomains.ps1` 默认 `-Changed` 只编改动涉及的 csproj，未覆盖该测试项目。替代方案为给 SessionId 加 string 隐式转换会削弱强类型约束故不取；验证：按 ci-unit-tests.yml 清单 53 个测试 csproj 全部编译通过，Abstractions.Primitives.Tools.Tests 233/233 通过，门禁全绿。 -->

- 第二十八批（蜂群批次：新增 13 个强类型 ID：`NodeId`/`ActorId`/`WorkerId`/`TargetId`/`StepId`/`AttachmentId`/`WorkspaceId`/`DeviceId`/`SecretId`/`PluginId`/`MemoryId`/`TodoId`/`ProcessId`）全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `已成功生成。0 个警告 0 个错误`，247 个项目输出，用时 00:01:41.14，退出码 0（日志 `.xxx/logs/build/20261225-061639-full.log`）。工作区 448 个已跟踪 `.cs` 修改 + 13 个新文件（`modules/abstractions/abstractions_primitives_shared/ids/`）。
- 第二十八批相关测试（`--no-build`，31 个测试项目）：`Abs.Core.Tests` 1953/1953（含 `TypedIdJsonContractTests` 152/152，新增 13 类型 × 4 条 JSON 契约）；`AsyncLock.Tests` 545/545；`Abstractions.Primitives.Tools.Tests` 233/233；`JoinCode.BclBridge.Tests` 41/41；`Host.Tests` 1591/1591；`Infra.Utils.Tests` 602/602（首跑 2 失败：`ContractChangeBroadcasterTests` 把 `AgentId` 字段与 string 比较，修正断言后全量 602/602）；`Infra.Services.Tests` 445/445；`Scheduling.Tests` 287/287；`Clock.Tests` 319/319；`Vault.Memdir.Tests` 514/514；`Vault.Other.Tests` 408/408；`Agents.Tests` 781/781（首跑 2 失败：`ForkSubAgentManagerActorTests` 两处 mock 回调第 4 参仍是 `string?` 导致 `SpawnSubAgentAsync` 匹配失败返回 null 使后台 fork 变 `ForkState.Failed`，改 `SessionId?` 后全量 781/781）；`Reasoning.Tests` 385/385；`Brain.Context.Tests` 1035/1035；`Brain.Other.Tests` 814/814；`Pipelines.Tests` 88/88；`Guard.Config.Tests` 1557/1557；`Guard.Hooks.Tests` 703/703；`Bridge.Tests` 639/639；`Dream.Tests` 228/228；`Hub.Tests` 66/66；`Hands.ToolHandlers.Tests` 851/851；`Hands.Shell.Tests` 552/552；`Hands.Skills.Tests` 112/112；`Gh.Tests` 898/898；`NativeGui.Core.Tests` 438/438；`NativeGui.Host.Tests` 68/68；`Integration.Tests` 524/525（1 跳过、0 失败）。
- 第二十八批既有失败/环境跳过：`Composition.Tests` 1758/1759（既有 `StatusCommandTest.Execute_HubProtocol_ShouldReportHubManagedNotMissing`，本机 Hub 凭据环境）；`NativeTui.Host.Tests` 194/195（既有 `SlashCommandSourceTests.Load_GeneratedCatalog_ArgumentValuesFromEngineTruth` 目录漂移）；`Plugins.Tests` 193/198（5 条 `NativePluginHostE2ETests.*` 因原生示例插件 DLL 未发布抛 `Xunit.SkipException`，属环境前置未发布，非本批引入）。
- 第二十八批门禁：`Verify-StyleGate.py`（总计 0 问题）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-JccaRegulation.py` 全部 exit 0；`git diff --check` exit 0；真机冒烟 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe --version` → `JoinCode v1.0.0.0` / `运行时: .NET 10.0.9`，退出码 0。
- 第二十八批未验证路径：未做 `jcc.exe` 全量交互真机演练（仅 `--version` 冒烟，JSON 裸字符串与各业务链路语义由 31 个测试项目覆盖）；未跑 CI 清单里本次无改动的其余测试项目；`Plugins.Tests` 原生插件 DLL 相关 5 条未验证。
- 第二十八批后续批次待办（本轮按范围保留 string）：Todo 链私有方法/DAG string 键、plugins AOT 注册表（清单 12/13）、`StepStatus`/`WorkflowStep.StepId`（清单 27/28）、`TeamMessage.SenderId` 等消息 DTO 字段、`SystemActuatorCommandContext.Backgrounded` 事件委托（`Action<..., string>`，当前无订阅者）、`TeamSendDirectMessageCommand.TargetAgentId` 上 `[StringLength(50)]` 对结构体失效需另行处理、`SubTaskIds` 列表仍 string、`DeferredMail.To/From` 与 `BridgeEvent`/NativeTui 镜像 wire 字段保持 string。

<!-- 🤖 Auto Decision: 13 个新 ID 一律采用 `readonly record struct` + `IComparable<T>` + 各自 `*IdJsonConverter`（`From(null/空串)` 归一化 `Empty`，`Parse(null)` 抛 `ArgumentNullException`，`TryParse` 对 null/空串返回 false，JSON 裸字符串、null 反序列化为 `Empty`、非字符串 token 抛 `JsonException`，不提供隐式 string 转换）；替代方案为 `sealed record class`（协议型 ID 先例）因这 13 个均为名称型/内部标识且无「未分配 null」语义区分需要，值类型可零分配与 `default` 等值故不取；验证：247 项目编译 0 警告 0 错误 + `TypedIdJsonContractTests` 152/152。 -->
<!-- 🤖 Auto Decision: 复合名别名（`parentAgentId`/`targetAgentId`/`senderAgentId` → `AgentId`，`parentSessionId`/`forkedSessionId` → `SessionId`，`subTaskId`/`ParentTaskId` → `TaskId`，`graphNodeId` → `NodeId`）复用既有强类型而非新建同名异义类型，避免同义类型分裂；明确保留 string 的清单（模型名、`toolId`、`languageId`、`analyzerId`、`ConsumerId`、`PartId`、`RuleId`、`groupId`、`policyId`、`userId`、`ItemId`、`CallId`）是语义非实体标识或与既有配置/协议枚举耦合；`EventId` 与 `Microsoft.Extensions.Logging.EventId` 冲突且为日志框架类型故不建同名强类型；验证：全仓编译通过。 -->
<!-- 🤖 Auto Decision: 本轮类型链收紧——`IAgentNameIndex.Find` / `IAgentService.FindAgentIdByNameAsync` 返回 `Task<AgentId?>`、`IAgentOutputChannelManager.GetDisplayMode` 返回 `AgentId?`（消除 P1 报告指出的不对称），同步 `SwitchCommand`/`RoomCommand`/`AgentNameIndexTests` 等调用点；替代方案为保留返回 string 仅在调用方包装会持续产生二次转换并丢失类型约束故不取；验证：`Agents.Tests` 781/781、`Host.Tests` 1591/1591 全绿。 -->
<!-- 🤖 Auto Decision: 桥接/协议边界保持 string 并在边界显式 `.Value`（`BridgeEvent` 与 NativeTui 镜像不引用主仓 IDs 程序集；`InProcessEventConsumer` 写 NativeTui 内存事件时 `.Value`；`TeamMessage`/`DeferredMail`/`SubTaskIds`/`WorkflowStep.StepId` 保留 string），与第二十五批结论一致；替代方案为给 NativeTui 镜像引入 IDs 依赖会扩大改动面并破坏镜像独立性故不取；验证：`NativeTui.Host.Tests` 194/195（既有失败）、`Integration.Tests` 524/525、`Host.Tests` 1591/1591。 -->
<!-- 🤖 Auto Decision: 行尾沿用各文件原有 BOM/行尾（不批量改 CRLF↔LF），与 `.editorconfig`/存量惯例一致，避免 448 文件无关行尾 diff；替代方案为统一转 LF 会引入整文件 diff 噪声且与既有文件惯例不一致故不取；验证：`Verify-LineEndings.py` 通过、`git diff --check` exit 0。 -->
<!-- 🤖 Auto Decision: 修复测试侧两处 Moq 残留（`ForkSubAgentManagerActorTests` 的 `SpawnSubAgentAsync` 回调第 4 参 `string?` → `SessionId?`；`ContractChangeBroadcasterTests` 的 `ToAgentId` 断言改 `.Value` / `FromAgentId`、`ToAgentId` 断言改 `AgentId.From(...)`）——接口强类型化后 Moq `It.IsAny<SessionId?>()` 与 `string?` 参数类型不匹配会让 Setup 失效、返回 null 并把后台 fork 推成 `ForkState.Failed` 的假失败；替代方案为给强类型加隐式 string 转换会削弱约束故不取；验证：`ForkSubAgentManagerActorTests` 18/18、`ContractChangeBroadcasterTests` 6/6 后全量 `Agents.Tests` 781/781、`Infra.Utils.Tests` 602/602。 -->

## 剩余任务分档与蜂群作业方案（2026-12-31）

复核扫描（脚本 `.xxx/id-scan/scan.py`，同口径 `\bstring\??\s+(@?[A-Za-z_][A-Za-z0-9_]*Id)\b`，`modules/**/*.cs` 排除 obj/bin）：**264 种 / 1323 处声明 / 584 文件**，与 2026-12-30 盘点一致。逐处清单 `.xxx/id-scan/string-id-occurrences.tsv`，kind 级判定 `.xxx/id-scan/triage.tsv`（264 种全量覆盖），波次单元 `.xxx/id-scan/wave-units.json`。

### 1. kind 级分档（264 种全量）

| 档 | 判定 | kinds | decls | 是否改代码 |
|---|---|---:|---:|---|
| F 假阳性 | 匹配到的是返回 string 的方法名（`GenerateTaskId()` / `GetDefaultModelId()` 等），不是 ID 声明 | 47 | 64 | 否（扫描口径扣除） |
| N 名称型 | `modelId` 160、`toolId` 88、`consumerId` 60、`groupId` 48、`ruleId` 44、`analyzerId` 26、`languageId` 18、`partId` 16、`policyId` 13、各种 `*ModelId` 等：配置名/常量名，约定第 8 条 | 84 | 649 | 否，保留 string |
| B 协议边界 | gh REST/GraphQL 字段、Bridge 协议、MCP 入参、Responses `call_id`、容器/组织等外部标识 | 20 | 40 | 否（边界 `.Value`/`From` 由所在单元判定） |
| C 既有类型收敛 | 复用既有强类型：`AgentId` 46、`SessionId` 15、`ProcessId` 13、`SwarmId` 11、`TaskId` 9、`ActorId` 8、`SceneId` 5、`TodoId` 5、`HookId` 3、`MessageId` 3、`StepId` 2、`SecretId` 2、`QueryId`/`ExecutionId`/`GoalId`/`RequestId`/`TargetId`/`PeerId` 各 1 | 46 | 128 | 是 |
| D 新建类型 | 跨方法/跨文件传递的实体标识，42 个候选新类型（见 §2） | 50 | 202 | 是 |
| M 同名异义 | 同名 kind 在不同文件语义不同：`nodeId` 56、`runId` 82、`jobId` 25、`repoId` 15、`planId` 13、`sourceId` 7、`projectId` 7、`parentId` 6、`childId` 6、`ownerId` 5、`rootId` 4、`changerId` 4、`instanceId` 3、`stepId` 3、`canonicalToolId` 2、`chatroomId` 1、`_ownerId` 1 | 17 | 240 | 逐处判定，预计约一半改 |

需要改代码的合计约 128 + 202 + ~120 = 450 处 / 约 150–200 文件；其余 700+ 处为「保留 string」判定，不改代码，只在 `triage.tsv` 留档。

### 2. 新建类型候选（42 个，D 档）

| 类型 | decls | 来源 kinds | 领域 |
|---|---:|---|---|
| `DagNodeId` | 32 | fromId 14、toId 14、changedNodeId 3、startId 1 | collections/structura DAG |
| `DagEdgeId` | 8 | edgeId | collections/structura DAG |
| `PeerId` | 9 | peerId 5、localPeerId 2、remotePeerId 2 | Bridge / PeerDiscovery |
| `ClaimId` | 8 | claimId | llm/reasoning |
| `CompatId` | 8 | compatId | services/bridge |
| `ExperimentId` | 8 | experimentId | 感知 |
| `RecommendationId` | 8 | recommendationId 5、recId 2、_activeExecutionRecommendationId 1 | 感知 |
| `CellId` | 7 | cellId | Notebook |
| `ElicitationId` | 7 | elicitationId | MCP elicitation |
| `FoldId` | 7 | foldId | 上下文折叠存档（NotebookService.SaveFoldArchive） |
| `ArchiveId` | 6 | archiveId | 上下文归档 |
| `EvidenceId` | 6 | evidenceId | llm/reasoning |
| `HandoffId` | 6 | handoffId | 上下文交接 |
| `MonitorId` | 6 | monitorId | 调度 MCP monitor |
| `DToTStateId` | 6 | stateId | brain_query/dtot |
| `PlanId` | 5 | currentPlanId（另吸收 planId 的计划域部分） | brain_planning |
| `FragmentId` | 5 | fragmentId | llm/reasoning |
| `RootMapId` | 5 | rootMapId | 上下文地图 |
| `OptionId` | 5 | optionId 4、defaultOptionId 1 | 感知 |
| `BridgeId` | 4 | bridgeId | services/bridge |
| `GrantId` | 4 | grantId | CLI 授权 |
| `PatientId` | 4 | patientId | 诊断 |
| `PersistId` | 4 | persistId | 二进制内容存储 |
| `BeeNodeId` | 3 | beeNodeId | llm/agents_swarm |
| `TicketId` | 3 | ticketId | 工具任务升级 |
| `TriggerId` | 3 | triggerId | 远程触发器 |
| `WatchId` | 3 | watchId | perception daemon |
| `CompactRunId` | 2 | _runId | 上下文压缩 |
| `BridgeSessionId` | 2 | bridgeSessionId | Bridge |
| `ConnectionId` | 2 | connectionId | MCP 传输 |
| `ExploreId` | 2 | exploreId | brain context |
| `ForwardId` | 2 | forwardId | SSH 转发 |
| `HandleId` | 2 | handleId | perception daemon |
| `ReportId` | 2 | reportId | 诊断/压缩报告 |
| `ProjectId`、`ContentId`、`EvaluationId`、`MapId`、`ReminderId`、`SegmentId`、`SourceItemId`、`StageId` | 各 1 | 同名 kind | 各所属域 |

### 3. 波次与蜂群单元（文件互斥，已脚本校验）

W1 独立域 11 单元并行（58 kinds / 200 decls / 98 文件并集，波内共享文件 0）：

| 单元 | 目标类型 | decls | 文件 |
|---|---|---:|---:|
| U1-DAG | `DagNodeId`、`DagEdgeId`（不含 EvidenceGraph.cs） | 38 | 4 |
| U2-推理图 | `ClaimId`、`EvidenceId`、`FragmentId`、`SourceItemId` + EvidenceGraph.cs 的 fromId/toId | 22 | 9 |
| U3-感知 | `ExperimentId`、`RecommendationId`、`OptionId`、`EvaluationId`、`WatchId`、`HandleId` | 27 | 10 |
| U4-折叠/Notebook | `CellId`、`FoldId` | 14 | 8 |
| U5-DToT | `DToTStateId` | 6 | 3 |
| U6-async_lock | `ProcessId` 收敛（host/target/peer/requesting/source ProcessId）、`ActorId` 收敛（caller/target/self/seen/callerId） | 21 | 12 |
| U7-Bridge | `BridgeId`、`CompatId`、`BridgeSessionId`、`PeerId`、`ForwardId` | 26 | 15 |
| U8-调度/MCP | `MonitorId`、`TicketId`、`ConnectionId`、`TriggerId` | 14 | 11 |
| U9-CLI 授权 | `GrantId`（含 canonicalToolId 参数位） | 4 | 4 |
| U10-杂项小类型 | `PersistId`、`PatientId`、`ReportId`、`MapId`、`ReminderId`、`ProjectId`、`ExploreId`、`SegmentId`、`StageId`、`ContentId` | 18 | 14 |
| U11-蜂群与 Elicitation | `BeeNodeId`、`ElicitationId` | 10 | 8 |

W2 上下文压缩族（1 单元，文件集中）：`RootMapId`、`ArchiveId`、`HandoffId`、`CompactRunId`、`PlanId`（5 kinds / 24 decls / 13 文件），并吸收 W4 里 `nodeId`（上下文地图）/`planId`（压缩管线）/`parentId`/`rootId` 的上下文域部分。

W3 既有类型收敛（35 kinds / 106 decls / 68 文件）：按既有类型拆组并行的子单元（`AgentId` 含 `senderId`/`captainId`/`coordinatorId`/`revokerId`/`trimmedId`/`originalAgentId`；`SessionId`；`SwarmId`；`TaskId`；`ActorId`/`ProcessId`；其余单点收敛）。

W4 混合 kind 逐处判定（17 kinds / 240 decls / 91 文件并集）：先出判定（每处的目标：保留 / 收敛 / 新建），再按判定改代码；新增类型回填到 `triage.tsv` 与本节。

W5 收口（主代理）：`TypedIdJsonContractTests` 补 4 条/类型、全仓编译、受影响测试、门禁脚本、四列验收表回填、提交。

### 4. 蜂群作业规程（硬性）

1. 蜂群（子代理）**不运行** `dotnet build/test`、门禁脚本、`jcc`，**不执行** `git commit/push`；只读代码与编辑文件（AGENTS.md §3.1-4 并行期间禁止提交）。
2. 主代理是唯一编译者：每波交付后跑 `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed -IncludeUntracked -NoAnalyzers`（增量）→ 失败按文件归因回传对应子代理修复（单单元最多 3 轮）→ 全绿后跑全量 `Build-AllDomains.ps1`。
3. 共享文件主代理独占：`test/unit/abs.core.tests/ids/TypedIdJsonContractTests.cs`、各项目 `GlobalUsings.cs`、本任务文档；子代理在回报里列出「需补 `global using JoinCode.Abstractions.Ids;` 的项目」和「需加 JSON 契约的类型」。
4. 每个子代理只领一个单元（一组目标类型 + `wave-units.json` 里的文件清单）；波内文件集合互斥（`waves.py` 校验 W1 冲突 0）。
5. 新建类型模板对齐既有 39 个：`readonly record struct` + `Empty`/`IsEmpty`/`From`/`Parse`/`TryParse`/`Value`/`ToString` + `IComparable<T>` + `XxxIdJsonConverter`（JSON 裸字符串，null 反序列化为空标识，非字符串抛 `JsonException`）；已有同名类型（含 gh 数值型 `RunId`/`PrId`/`RepoId` 等）一律复用不新建。
6. 子代理交付：新增 `ids/XxxId.cs`、迁移调用点（边界处 `From`/`.Value`）、回报（改动文件、残留 `string xxxId` 清单、需补 using 项目、需补 JSON 契约类型）。
7. 每波收口：主代理补 JSON 契约 → `TypedIdJsonContractTests` + 受影响测试项目全绿 → 门禁（`Verify-StyleGate.py`/`Verify-DocMetadata.py --check-index`/`Verify-TaskNumbering.py`/`Verify-LineEndings.py`/`Verify-JccaRegulation.py`）→ 回填本表 → 一次 commit。

### 5. 剩余波次四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| W1 十一单元（§3 表，37 类型；DagNodeId/DagEdgeId 落 `Structura.Dag`，其余落 `ids/`） | 各单元清单文件 | 是 | 全仓 241 项目编译通过；`TypedIdJsonContractTests` 324 项通过 |
| W2 上下文压缩族（`RootMapId`/`ArchiveId`/`HandoffId`/`CompactRunId`/`PlanId`） | brain_context_compact / abstractions interfaces | 是 | 同上；Brain.Context.Tests 1103 项通过 |
| W3 既有类型收敛（`AgentId`/`SessionId`/`SwarmId`/`TaskId`/`ActorId`/`ProcessId` 等） | 68 文件 | 是 | 同上；AsyncLock.Tests 545、Agents.Tests 856、Bridge.Tests 639 项通过 |
| W4 混合 kind 逐处判定（17 kinds / 240 处；5 单元 GH/ABS/CORE/OTHER/BRAIN，新建 `ContextNodeId`） | `triage.tsv` M 档 | 是 | 全仓编译通过；Structura 397、Reasoning 385、Scheduling 287、Brain.Other 853、Composition 1836、Mcp 456、McpToolDispatch 572 等 16 个项目全绿 |
| W5 收口（JSON 契约 + 全仓编译 + 测试 + 门禁 + 提交） | `TypedIdJsonContractTests`（主文件 + Wave1/2/3 分卷）、各 `GlobalUsings.cs` | 是 | 全仓 241 项目 0 错；5 项文档/样式门禁通过；`ArchitectureGate -Mode Validate` 仅剩存量未授权跨域（本次零 csproj 改动） |

### 6. W4 逐处判定结论与裁决（2026-12-31）

**判定口径**：每处按「① 语义一致的既有类型直接复用 → ② 新建 → ③ 保留 string（写出理由）」处置。5 单元改代码文件与保留项明细记录在各单元回报（主代理归档于任务对话），`triage.tsv` 的 M 档结论如下。

- **新建 1 个**：`ContextNodeId`（`ids/ContextNodeId.cs`）——上下文地图折叠索引树节点标识（root/chunk 及父/子引用），消费于 `IContextMapIndexStore`、`FileContextMapIndexStore`、`ContextMapFoldService`；契约测试见 `TypedIdJsonContractTests.Wave3Ids.cs`。
- **复用既有类型**：`nodeId` → DAG 公共 API 用 `DagNodeId`、蜂群用 `BeeNodeId`、GitHub GraphQL 节点用 `NodeId`、上下文地图节点用 `ContextNodeId`、recall 地图用 `MapId`；`changerId` → `WorkerId`；`chatRoomId` → `TeamId`（ADR 0109）；`planId` → `PlanId`（压缩管线与 plan 模式）；`rootId` → `RootMapId`；`runId`（压缩台账）→ `CompactRunId`；`parentId`/`childId`（GitHub 子 issue）→ `NodeId`；`stepId`（工作流步骤）→ `StepId`；`projectId`（memdir）→ `ProjectId`；`sourceId`（证据图边）→ `EvidenceId`。
- **保留 string（有据）**：GitHub API DTO/KV 缓存键/可选 `job_id` 过滤串与 YAML job 名；源码生成器 emit 文本与 `.NET Attribute` 构造参数（struct 不能作 ctor 参数/const）；MCP 入参边界；wire/协议记录字段；`IAotHandlerRegistry`/`ICodeIndexerRegistry` 等跨层接口契约（单端强类型会断编译）；背压通道参与者与监督树子 Actor 句柄（与同侧 string 字典键同型）；复合键 `InstanceId`（`toolName#pid`）；装配计划名（YAML 目录键）。
- **架构裁决**：`DagNodeId`/`DagEdgeId` 置于 `modules/collections/structura/dag/`（`namespace Structura.Dag`）而非 `ids/`——`collections->abstractions` 跨域依赖不在架构 baseline 授权集合，新增需走基线/ADR 流程；该两型仅被 Structura 域内公共 API 与消费方 `global using Structura.Dag;` 使用。
- **未在本任务强类型化（登记）**：`DagNode<T>.Id`、`WorkflowRunState.StepStatuses` 字典键、`SwarmBeeRecord.DependsOn`/`WorkflowStep.DependsOn` 列表、GitHub handler 层宽容解析 `runId`（与 gh `RunId` long 结构语义不同）、`ICodeIndexerRegistry.repoId`（MCP 入参 + 注册表键）。

<!-- 🤖 Auto Decision: DagNodeId/DagEdgeId 落 Structura.Dag 而非 ids/ | 原因: collections 域零跨域 ProjectReference，架构门禁 baseline 不含 collections->abstractions | 替代: 新增授权域对或立 ADR（未做，需用户裁决） | 验证: 全仓 241 项目编译通过，ArchitectureGate 无新增 csproj 边 -->
<!-- 🤖 Auto Decision: W4 新建 ContextNodeId 而非复用 MapId/NodeId | 原因: 折叠索引树节点（root/chunk 及父/子引用）与 MapId（recall_map 边界）、NodeId（通用图/装配节点）层位不同 | 替代: 合并到 MapId（改动面限 3 文件 + 3 测试） | 验证: TypedIdJsonContractTests 324 项通过、Brain.Context.Tests 1103 项通过 -->
<!-- 🤖 Auto Decision: W4 其余 M 档以复用既有类型为主、保留 string 为辅 | 原因: 同名 kind 语义分裂（DAG/蜂群/地图/AOT/GitHub 节点各不相同），且生成器 emit 文本、Attribute 参数、跨层接口契约与 wire DTO 不适合强类型 | 替代: 按 kind 一刀切新建 17 个类型（会撞名且断下游） | 验证: 全仓编译 0 错，16 个受影响测试项目全绿 -->
