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
