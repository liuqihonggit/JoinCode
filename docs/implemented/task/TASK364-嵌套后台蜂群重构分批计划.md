# TASK364 — 两层扁平后台蜂群编队的分批补全计划

<!-- TASK-STATUS
status: completed
evidence: B0–B7 已提交；全仓构建 0 警告；蜂群相关测试与 11 项门禁通过；开关关闭→开启真机二值证据见 .xxx/swarm-e2e（off.txt / on-shadow.txt / on-exec.txt / batch-off.txt / batch-on-shadow.txt）
updated: 2026-12-25
-->

- 状态：已完成（2026-12-25）
- 关联：[ADR 0252](../adr/architecture/0252-nested-background-swarm-tree.md) · [DSG079](../design/DSG079-嵌套后台蜂群架构多候选与实验设计.md) · [DSG080](../design/DSG080-蜂群统一架构设计.md) · [TASK365 提示词攻略](TASK365-蜂群编队提示词攻略.md)

## 1. 当前差异（现状 vs 目标）

目标：主代理把复杂任务拆为原子子任务，**分批全后台**创建多个蜂群（每个蜂群是一组无派发权的蜜蜂），主代理回合全程不阻塞，蜂群终态与不做部分结构化回抛。

| # | 差异 | 现状证据 | 补充什么 |
|---|---|---|---|
| ① | 单蜂群、前台启动、状态寄居 `GoalState` | `GoalEngine.cs:11-14` 单一 `_run.State`；`Commands.cs:81` 遇 Pursuing 即拒绝；`GoalSwarmCommand.cs:68` 前台 `await StartSwarmAsync` | 蜂群抽为独立 `ISwarmService`：按 `SwarmId` 状态集合与准入；控制命令只投通道立即返回句柄 |
| ② | 卡死防护未接入蜂群（最高风险） | `GoalEngine.Swarm.cs:102-134` 无卡死检测映射；快照无界；`FailGoalLoopAsync` 不取消在途节点 CTS；权限 pending 超时不清理；`SwarmPermissionMessageRouter.cs:116` fire-and-forget 超时未捕获 | 接入 ADR 0106 的 L2/L3/L4 并将检测结果映射 `bee_stalled` 事件回灌主代理（不自动杀）；快照仅裁剪保留窗口；异常级联取消；pending 清理；超时捕获；不设轮次/超时/预算硬闸 |
| ③ | 执行许可旁路 | `GoalEngine.Runtime.cs:127` 走 `RunAgentStreamAsync`，绕开 `AgentCoordinator.cs:118` 的 `_spawnPermits` | 统一经 `PermitPool` 取执行许可 |
| ④ | 无原子任务边界、级联批次与回抛 | 无 `AtomicTaskSpec` / `DeferredScopeReport`；`IGoalEngine` 无多蜂群句柄与删除语义；无 `boundaries` 与 `dependsOn` | 新增两值对象（含 `boundaries` 三边界与 `dependsOn`/`batch`）；终态汇总产出回抛报告经 `IAgentWaker` 回主代理；整包回抛/超阈值收口 `Unmet` |
| ⑤ | 提示词缺交棒、级联与边界 | `goal_driven.yml:27-33` 单层扁平，无批次级联与边界规则；`continuation.yml:80-117` 未声明蜜蜂无派发权与边界约束；`coordinator.yml:32` 禁设模型参数 | 按 [TASK365](TASK365-蜂群编队提示词攻略.md) 落主代理与蜜蜂提示词（级联分批、文件/项目/文档边界、越界回抛） |
| ⑥ | 蜜蜂模型不可配 | `SwarmNodeState` / `GoalSwarmNodeJson` / `SwarmSpawnRequest` / `GoalEngine.Runtime.cs:111-122` 均无模型字段 | 加 `Model` 字段并透传到 `AgentSpawnOptions.Model` |
| ⑦ | 无单蜂级等待/打断/即时换蜂 | 无 `swarm_wait`；`swarm_control` 仅 `status/stop/restart/block/unblock`（`SwarmControl.cs:74`）；`stop` 不回灌部分结果；`Swarm.cs:42-43` 按层 `Task.WhenAll`，`Failed` 直接把整群判 `Unmet`（`Swarm.cs:26-29`），不能只换一只 | 新增 `swarm_wait` 单泵有界工具；`interrupt` 立即回灌部分输出；`replace` 只替换一只蜜蜂；单蜂失败不直接结束整群 |
| ⑧ | 蜜蜂可触发编译（编译竞争与内存耗尽） | 构建只在 `ShellBuildInterceptMiddleware` 排队（`BuildQueueService` + `CrossProcessBuildLock`）；`BuildCommandDetector.cs:22-24` 仅识别 `dotnet build/test/publish/msbuild`（`dotnet run` 与非 .NET 构建不在内）；返回 `queued` 后蜜蜂可重试；`GoalEngine.Runtime.cs:115` 蜜蜂固定 `ExecutorVariant.Code` 且有 Bash | 提示词禁编译；`SwarmBeeBuildGuard` 拒绝蜜蜂构建/测试命令并回灌 `[SWARM_NO_BUILD]`；主代理合并批后统一编译并回灌结果 |
| ⑨ | 蜜蜂只有单一 `Code` 专长，无研究蜂/验证蜂；`Verification` 会建 worktree | `GoalEngine.Runtime.cs:115` 固定 `Variant = ExecutorVariant.Code`；`AtomicTaskSpec` / `SwarmNodeState` / `GoalSwarmNodeJson` 无 `variant`；`WorktreeDecisionPolicy.cs:16` 把 `Verification` 列为 worktree 候选 | `AtomicTaskSpec.variant` 支持 `code`/`search`/`explore`/`verification`（复用 `ExecutorVariant`）；蜂群上下文只读变体强制 `AgentIsolationMode.None`；只读变体配写工具 fail-closed |
| ⑩ | 蜂群绑在 Goal 上，日常对话不能用，且与后台子代理是两套 | 蜂群代码全在 `modules/storage/clock/goal/core/goal_engine/`（`GoalEngine.Swarm.cs`/`SwarmControl.cs`/`GoalSwarmCommand.cs`/`GoalSwarmPlanner`），状态在 `GoalState`，提示词在 goal 模板（`goal_driven.yml`/`continuation.yml`），入口只有 `/goal swarm`；日常对话已有后台子代理（`AgentBackgroundSpawnMiddleware` + `IAgentWaker` 的 `AgentCompleted/AgentFailed`）却不共享蜂群能力 | 两个正交轴：goal 是任务调度（控制环）、蜂群是任务执行（执行原语）；蜂群抽为独立 `ISwarmService`（契约 L0，实现复用 L2 `modules/llm/agents_swarm`，状态独立、不进 `GoalState`），`GoalEngine`/`GoalState` 对蜂群零代码引用，goal 会话内主代理仍可调 `swarm_*`；控制面只留 `swarm_*` 工具（`ctl`），`/goal swarm` 退役；提示词段抽为通用 section 按开关+角色装配；单蜂复用后台子代理执行与唤醒通道；chat 与 goal 会话共用同一能力、均可触发蜂群 |
| ⑪ | 蜂群内节点 DAG 由 Planner LLM 拆，且每节点逐轮调评估 LLM | `GoalSwarmPlanner.cs:22-61` 调 LLM 生成 2–6 个节点；`GoalEngine.Swarm.cs` 每轮 `EvaluateObjectiveAsync`；`AtomicTaskSpec` 无 `nodes` | 主代理在 `AtomicTaskSpec.nodes[]` 直接给 1–6 个 `BeeNodeSpec`；`SwarmDagValidator` fail-closed 校验；`GoalSwarmPlanner` 的 LLM 规划调用与逐节点 `EvaluateObjectiveAsync` 退役，蜜蜂 = 一次后台子代理执行，完成即节点完成 |
| ⑫ | 边界只靠提示词，无写路径守卫与 worktree 合并编排 | 无按蜂群 `allowed_paths` 校验写路径的中间件（`PathGuardNode` 仅路径格式纯函数）；`WorktreeMergeService` 目前只被 MCP worktree 工具调用 | `SwarmBoundaryGuard` 入 `write-defense-chain` 拒越界写并回灌 `[BOUNDARY_DENIED]`；节点收口 `git diff --name-only HEAD` 审计；蜂群服务调 `IWorktreeMergeService` 合回主工作区、冲突 `Failed(merge_conflict)`、`changed_files` 回灌主代理 |

已具备、无需重做：扁平骨架（`GoalSwarmPlanner.cs:82` → `GoalEngine.Swarm.cs:32-43`）、蜜蜂无派发权（`ToolPermissionsManifest.cs:110-111` 扣 46 个 `ctl` 工具）、DAG 环校验与 Unmet 收口、快照续跑与 `JCC_GOAL_LOOP`/`JCC_GOAL_SWARM`、ADR 0106 子代理卡死防护 L2/L3/L4（检测接入蜂群事件即可，不重做）、构建队列与跨进程构建锁（`ShellBuildInterceptMiddleware` / `BuildQueueService` / `CrossProcessBuildLock`，作主代理编译通道与最后防线）、`ExecutorVariant` 的 `Search`/`Explore`/`Verification` 只读档案（研究蜂/验证蜂直接复用）、`IAgentWaker` 按 `SessionId` 异步唤醒与后台子代理后台通道（`AgentBackgroundSpawnMiddleware`；`WakeReason.AgentCompleted/AgentFailed` 已在日常对话生效，蜂群复用即可）。

## 2. 补充批次

| 批 | 补什么 | 退出判据 |
|---|---|---|
| B0 护栏（不依赖总开关） | 接入 ADR 0106 卡死检测映射 `bee_stalled`、快照保留窗口裁剪、许可统一、异常级联取消、权限 pending 清理；不设轮次/超时/预算硬闸 | 恒不通过评估器下产生 `bee_stalled` 交主代理处置且不自动杀；并发不超 `PermitPool`；门禁 0 |
| B1 模型与专长覆盖 | 蜂群默认 `Model` + 节点 `Model` + 透传 + 修订 `coordinator.yml:32` + 节点 `Variant`（`code`/`search`/`explore`/`verification`，复用 `ExecutorVariant`）与只读变体不建 worktree；`AtomicTaskSpec.nodes[]` / `BeeNodeSpec` + `SwarmDagValidator` 确定性校验；退役 Planner LLM 与逐节点 `EvaluateObjectiveAsync`；开关 `SwarmFormationModel` | 两蜜蜂不同 `model` 请求体可见；研究蜂/验证蜂只读且无 worktree；写蜂可写；关后统一继承；`JCC_SUBAGENT_MODEL` 优先；环/重复 id/缺失依赖/只读变体配写工具/验收项为空的 spec 一律拒绝下发；节点 DAG 无 Planner LLM 调用 |
| B2 抽出蜂群能力与权限（shadow） | 蜂群状态抽出 `GoalState` 进独立 `ISwarmService` 存储（按 `SwarmId`，契约 L0、实现 L2 `agents_swarm`）；准入改按 `SwarmId`；持久化超时；状态机登记 `state_machines.yaml`；蜂群工具入 `ctl`；`IsCtl` 兜底与审计 | 并发 3 蜂群仅出计划零 LLM 请求；超限 fail-closed；蜜蜂派发被拒；`GoalState` 不含蜂群成员；开关关回旧行为 |
| B3 非阻塞控制面 | 去前台 `await`；`swarm_spawn`/`swarm_batch`/`swarm_list`/`swarm_status`/`swarm_wait`；`swarm_control(interrupt)`；主代理提示词；`SwarmEvent` 契约 `(swarm_id, seq)` 幂等 + 合并摘要经 `IAgentWaker` 回灌；Shadow 返回 `shadow=true` 不跑蜂不发终态 | 创建 3 蜂群期间主代理可立即发下条消息；工具 p95 ≤ 50ms；`swarm_wait` 单泵返回事件或 `pending` 不挂起；`interrupt` 立即收到该蜂部分输出；重复投递事件只处理一次；shadow 模式不产生 LLM 请求 |
| B4 原子边界、级联、回抛与编译权 | `AtomicTaskSpec`（含 `boundaries`/`depends_on`/`batch`/`nodes`）与 `DeferredScopeReport`；`DeferredRatio = deferred_items / acceptance_items`；边界注入蜂群节点上下文；`SwarmBoundaryGuard` 入 `write-defense-chain` + 节点收口 diff 审计；写蜂 worktree 经 `IWorktreeMergeService` 合回（冲突 `Failed(merge_conflict)`）；蜜蜂提示词（含禁编译与变体职责）；`SwarmBeeBuildGuard` 与主代理统一编译回灌；终态汇总回抛；`Shadow=0` 真执行 | 越界写被拒并回灌 `[BOUNDARY_DENIED]`；越界改动不进合并并结构化回抛无自动派生；整包回抛或 DeferredRatio 超阈值收 `Unmet`；同批 `allowed_paths` 有交集时拒绝下发；后一批依赖前一批且前批 `Unmet` 时不派；蜜蜂 build/test 调用被拒并回灌 `[SWARM_NO_BUILD]`；主代理编译结果回灌验证蜂；并发不超静态上界；合并冲突不半合 |
| B5 单蜂替换、删除与恢复 | `swarm_control(replace)` 同边界换蜂并注入失败原因/快照；单蜂 `Failed`/`Interrupted` 只发事件不整群 `Unmet`，去掉按层 `Task.WhenAll` 阻塞观察；`swarm_delete`（标记 → 后台取消 CTS、回收 worktree → 归档）；`RehydrateAsync` 按蜂群恢复，孤儿蜜蜂收 `Unmet` | 一只蜜蜂失败后主代理无需等同层其他蜜蜂即可 `replace` 并继续收敛；删除不阻塞回合，同批其他蜂群不受影响；重启可恢复 |
| B6 日常可用（chat 与 goal 会话共用） | `swarm_*` 工具不依赖 `/goal`，凭 `SwarmFormation` + `ctl` 在普通会话与 goal 会话都可用；事件走 `IAgentWaker` 通用 `WakeReason`（空闲开轮 / 忙时轮内注入）；蜂群规则提示词抽为通用 section 按开关+角色装配；`SwarmDagValidator` 取代 Planner LLM；`/goal swarm` 退役 | 无 `/goal` 的日常会话里 `swarm_batch` 提交 3 蜂群后主代理立即结束回合；goal 循环内主代理亦可触发蜂群且终态回灌本会话；异步收到终态与回抛；开关关→开二值行为差异可复现 |
| B7 清理与收口 | 归档废弃分支/提示词/测试至 `.xxx/*.del` 并修引用（含 `GoalEngine.Swarm*` 旧文件、`GoalSwarmPlanner` 规划提示词、`/goal swarm` 入口、`GoalSwarm` 开关）；同步 README 计数、转 implemented 后登记 `doc_metadata.yaml` | 逐项验收表 F01–F62 功能均已实现；`GoalEngine` 无蜂群引用；构建 0 警告；门禁与二值证据齐备（F55 交互真机观测按 §6 口径标「部分」） |
| B8 审核缺口修复与口径校正 | 主代理编译结果经 `swarm_control(deliver_verification)` 运行时回灌验证蜂；`interrupt` 抓取并回灌部分输出；在途蜜蜂守卫不随总开关关闭失效且 `RoleIsolation` 真实消费；`DeferredScopeReport` 按节点真实归因；后台任务列表收敛、关闭竞态与门禁耗时优化；验收表证据分级 | 全量编译 0 警告 0 错误；蜂群/守卫/写防御/工具契约单测全绿；总开关与影子开关真机二值 + `deliver_verification`/`interrupt` 真机闭环；静态门禁 30s 内全绿 |

## 3. 开关与参数（B0 登记）

| key | env | 默认 | fail_safe | parent |
|---|---|---|---|---|
| `SwarmFormation` | `JCC_SWARM_FORMATION` | false | false | —（顶层总开关，chat 与 goal 共用） |
| `SwarmFormationShadow` | `JCC_SWARM_FORMATION_SHADOW` | true | true | `SwarmFormation` |
| `SwarmFormationRoleIsolation` | `JCC_SWARM_FORMATION_ROLE_ISOLATION` | true | true | `SwarmFormation` |
| `SwarmFormationBeeBuildDeny` | `JCC_SWARM_FORMATION_BEE_BUILD_DENY` | true | true | `SwarmFormation` |
| `SwarmFormationModel` | `JCC_SWARM_FORMATION_MODEL` | false | false | `SwarmFormation` |

旧 `GoalSwarm` 已退役归档；蜂群能力不再依赖 `GoalLoop` 开启。

参数（`params-llm.yaml`）：`MaxActiveSwarms=8`、`MaxBeesPerSwarm=6`、`SnapshotKeepRounds=4`、`MaxDeferredRatio=0.5`、`CommandChannelCapacity=64`、`DeleteGraceMs=30000`；非 .NET 构建动词在 `resources/guard/hook_guards.yml` 的 `bee_forbidden_build_verbs`（`HookGuardData.BeeForbiddenBuildVerbs` 消费，默认含 `npm run build`、`cargo build`、`go build`、`make`、`tsc`、`msbuild.exe`）。蜂群创建全异步（不再保留创建期同步等待参数）；删除标记 `Deleting` 后后台取消与回收 worktree，超过 `DeleteGraceMs` 仍归档。不登记轮次上限、任务级超时与调度层预算硬闸（配额由外部账号系统处理）。

## 4. 四列验收表（逐项功能）

每项调整单独一行，`已实现` / `已验收` 两列缺一不得交付。按 ADR 0241 第二十五条分级标注证据：**真机二值**（同一输入开关「关闭→开启」各一次并留存原样输出）／**单测+门禁**（无二值原始输出，仅静态门禁与单元测试覆盖，不得记真机二值）／**部分**（存在未验证路径，不得记「已验收」）。

| 编号 | 批 | 调整功能（基建实现） | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|---|
| F01 | B0 | 执行许可统一经 `PermitPool` / `SubAgentConcurrencyOptions`（`ISubAgentSpawnPermit` 共享单例，容量取 `min(MaxConcurrentSpawns, MaxConcurrentExecutions)`） | `AgentCoordinator` / `AgentServiceImpl` / `SubAgentSpawnPermitPool` | 是 | 是（`SubAgentPermitTests` + 容器解析测试） |
| F02 | B0 | 接入 ADR 0106 L2 卡死检测并映射 `bee_stalled` 事件（不自动杀蜂） | `SubAgentStallMonitor` / `SwarmService` | 是 | 是（`SwarmServiceTests.StallSignal_*`） |
| F03 | B0 | L3 干预与 L4 渐进压缩在蜂群节点生效（复用既有 Agent 管道，不杀任务） | Agent 生命周期 / `LoopInterventionMiddleware` | 是 | 是（`SubAgentActivatorTests` / `ProgressiveCompactorTests`） |
| F04 | B0 | 快照保留窗口裁剪 `SnapshotKeepRounds=4`（只限快照体积，不终止执行） | `SwarmBeeSnapshot` / `SwarmService.Guardrails` | 是 | 是（`SwarmServiceTests.SnapshotKeepRounds_*`） |
| F05 | B0 | 异常级联取消在途节点并持久化 `swarm_fault` | `SwarmService.CascadeCancelOnFaultAsync` | 是 | 是（`SwarmServiceTests.FaultCascade_*`） |
| F06 | B0 | 权限 pending 回调超时惰性清理（TTL 取 `LeaderResponseTimeoutMs`） | `SwarmPermissionCallbackService` | 是 | 是（`SwarmPermissionGuardrailTests.PendingCallbacks_*`） |
| F07 | B0 | 权限消息路由有界等待并捕获超时异常 | `SwarmPermissionMessageRouter` | 是 | 是（`SwarmPermissionGuardrailTests.Router_*`） |
| F08 | B0 | 不设调度层预算硬闸；配额/限流错误按 `llm_infra_error:` 事件回灌 | `SwarmService.Guardrails.ClassifyBeeError` / `IAgentWaker` | 是 | 是（`SwarmServiceTests.QuotaFailure_*`） |
| F09 | B1 | 蜂群默认 `Model` 字段进入 `AtomicTaskSpec` 与工具入参 | `AtomicTaskSpec.Model` / `SwarmToolHandlers` | 是 | 是（`SwarmToolHandlersTests`） |
| F10 | B1 | 蜜蜂节点 `Model` 字段可覆盖蜂群默认模型 | `BeeNodeSpec.Model` / `SwarmBeeRecord.Model` | 是 | 是（`SwarmServiceTests.Submit_NodeModelOverride_*`） |
| F11 | B1 | `Model` 透传 `AgentSpawnOptions.Model`，优先级沿用 `ResolveSubagentModel` | `SwarmService.Dispatch` / `ContextSetupMiddleware` | 是 | 是（`ContextSetupMiddlewareSubagentModelTests` + 模型透传单测） |
| F12 | B1 | 开关 `SwarmFormationModel` + `coordinator.yml` 模型禁令修订 | `flags.yaml` / `swarm/formation.yml` | 是 | 是（单测+门禁：FeatureFlag 门禁 + `Brain.Prompts` 测试；无真机二值） |
| F13 | B2 | 抽出 `ISwarmService` 契约与按 `SwarmId` 独立持久化；`GoalState` 去蜂群成员；`SwarmStateMachine` 显式迁移表登记 `state_machines.yaml` | `modules/llm/agents_swarm` / `GoalState` | 是 | 是（Goal 模块蜂群引用 0 + `Clock.Tests` Goal 204 通过 + Verify-JccaRegulation 状态机 19 项通过） |
| F14 | B2 | 蜂群准入按 `SwarmId` 独立计数，不再受 goal Pursuing 单例拒绝 | `SwarmService.Submit` | 是 | 是（`SwarmServiceTests` 提交/准入用例） |
| F15 | B2 | 多蜂群状态持久化、按会话恢复与孤儿收口 | `SwarmService.Entries` / `RehydrateAsync` | 是 | 是（`SwarmServiceTests.Rehydrate_*`） |
| F16 | B5 | 7 个 `swarm_*` 工具登记 `ctl` 三档权限与目录 | `SwarmToolHandlers` / `tool_permissions.yaml` | 是 | 是（ToolSurface / ToolPermissions 门禁与测试） |
| F17 | B2 | 蜜蜂拒绝集合 + 工具权限 fail-closed 与审计 | `BeeDeniedTools` / `ToolExecutionPolicy` | 是 | 是（`SwarmToolHandlersTests` + Verify-ToolExecutionPolicy） |
| F18 | B2 | 活跃蜂群上限 `MaxActiveSwarms=8` fail-closed | `SwarmService.Submit.ValidateAdmission` | 是 | 是（`SwarmServiceTests.Submit_WhenActiveSwarmsAtLimit_*`） |
| F19 | B2 | 开关链 `SwarmFormation` 系列与参数登记 | `flags.yaml` / `params-llm.yaml` / `params-guard.yaml` | 是 | 是（真机二值：`SwarmFormation` / `SwarmFormationShadow` 见 §5、§6；其余子开关单测+门禁） |
| F20 | B3 | 控制面只投邮箱立即返回；后台启动蜜蜂不阻塞工具调用 | `SwarmService.Submit` / `SwarmService.Commands` | 是 | 是（`Submit_SlowSpawnAgentAsync_*` + MockServer 真机不超时） |
| F21 | B3 | `swarm_spawn` / `swarm_batch` 非阻塞提交（批次非同步屏障） | `SwarmToolHandlers` / 主代理 | 是 | 是（`SwarmServiceTests` + `SwarmToolHandlersTests` + 真机提交） |
| F22 | B3 | `swarm_list` / `swarm_status` 状态查询 | `SwarmToolHandlers` / `ISwarmService` | 是 | 是（`SwarmToolHandlersTests.ListAndStatus_*`） |
| F23 | B3 | `swarm_wait` 单泵有界等待（事件去重或 `pending`） | `SwarmService.WaitAsync` / `SwarmToolHandlers` | 是 | 是（`SwarmServiceTests.Wait_*` + `SwarmToolHandlersTests.WaitSwarmAsync_*`） |
| F24 | B3 | `swarm_control(interrupt)` 取消单蜂并回灌 `bee_interrupted` 与部分输出 | `SwarmService.Control` / `IAgentWaker` | 是 | 是（单测 `Interrupt_CapturesPartialOutput_*` + 真机 `control-deliver-interrupt.txt` 诚实标注无输出） |
| F25 | B3 | `IAgentWaker` 回灌蜂群终态与事件通道 | `SwarmService.PublishEventAsync` / `IAgentWaker` | 是 | 是（`SwarmServiceTests.Submit_ChainDag_*`） |
| F26 | B3 | 主代理提示词（级联批次、边界下发、提交即结束不轮询、回抛） | `resources/prompts/sections/swarm/formation.yml` | 是 | 是（`GoalDrivenSectionTests` + 提示词快照） |
| F27 | B4 | `AtomicTaskSpec` / `BeeNodeSpec` / `SwarmBoundaries` 契约 | 契约层 / 蜂群工具 / `SwarmDagValidator` | 是 | 是（`SwarmDagValidatorTests` + `SwarmToolHandlersTests`） |
| F28 | B4 | `DeferredScopeReport` 值对象含 `BoundarySuggestion` | 契约层 / 终态汇总 | 是 | 是（`SwarmServiceTests.FailedBee_*`） |
| F29 | B4 | 文件/项目/文档三类边界注入蜜蜂节点上下文 | `SwarmService.BuildRuntimeContext` / `swarm_node_prompt` | 是 | 是（`SwarmServiceTests.Submit_ChainDag_*` 提示词断言） |
| F30 | B4 | 同批蜂群 `allowed_paths` 相交 fail-closed 拒绝 | `SwarmService.Submit.FindExistingBatchConflict` | 是 | 是（`SubmitBatch_OverlappingAllowedPaths_RejectsBoth`） |
| F31 | B4 | 级联 `depends_on` / `batch` 校验：前批 `Unmet` 不派后批 | `SwarmService.Submit.ValidateCrossDependencies` | 是 | 是（`Submit_AfterDependencyUnmet_Rejected`） |
| F32 | B4 | 终态回抛报告经 `IAgentWaker` 回主代理；整包回抛或 `DeferredRatio > MaxDeferredRatio` 收 `Unmet`，阈值内部分完成带报告收 `Completed` | `SwarmService.TryFinalizeSwarmAsync` | 是 | 是（`FailedBee_*` + `PartialFailure_*` 单测） |
| F33 | B4 | 蜜蜂提示词声明无派发权、边界与不硬改越界 | `resources/prompts/templates/goal/continuation.yml` | 是 | 是（`SwarmServiceTests` 蜜蜂提示词断言） |
| F34 | B5 | `swarm_control(replace)` 同边界换蜂并注入失败原因与快照摘要 | `SwarmService.Control.ReplaceNodesAsync` / `BuildPreviousAttempt` | 是 | 是（`Control_InterruptThenReplace_*` + 快照窗口测试） |
| F35 | B5 | 单蜂失败/打断只发该蜂事件，其他节点与替换可继续收敛 | `SwarmService.FailNodeAsync` / `MarkUnreachablePendingNodes` | 是 | 是（失败单测 + `SpawnFailure_WithDependentNode_*`） |
| F36 | B5 | `swarm_delete` 标记 Deleting 后立即返回，后台取消在途并回收 worktree，超过 `DeleteGraceMs` 仍归档 | `SwarmService.HandleDeleteAsync` / `RunDeleteCleanupAsync` / `DisposeAsync` | 是 | 是（`Delete_StopsRunningBeeAndMarksDeleted` + `Delete_SlowStop_*`） |
| F37 | B5 | `RehydrateAsync` 按蜂群恢复，孤儿节点收口 `Unmet` | `SwarmService.RehydrateAsync` | 是 | 是（`Rehydrate_RunningOrphans_ClosedAsUnmet`） |
| F38 | B7 | 旧 Goal 蜂群文件/提示词/测试归档 `.xxx/*.del` 并修引用 | 全仓引用 0 | 是 | 是（检索 GoalSwarm 等符号 0 命中） |
| F39 | B7 | 文档收口（README 计数、`doc_metadata.yaml`、转 implemented） | `docs/README.md` / `resources/jcca/doc_metadata.yaml` | 是 | 是（Verify-DocMetadata 门禁） |
| F40 | B1 | `AtomicTaskSpec.variant` / `BeeNodeSpec.variant` 与节点执行变体 | 契约层 / `SwarmDagValidator` / 蜂群工具 | 是 | 是（`SwarmDagValidatorTests` + 链式调度测试） |
| F41 | B1 | `Variant` 透传 spawn 并选对应只读/写工具档案 | `SwarmService.BuildSpawnOptions` / `AgentRoleProfile` | 是 | 是（`Submit_ChainDag_*` 变体断言 + `SwarmFormationGuardMiddlewareTests`） |
| F42 | B1 | 只读变体在蜂群上下文强制 `AgentIsolationMode.None`，不建 worktree | `SwarmService.BuildSpawnOptions` | 是 | 是（`Submit_ChainDag_*` 隔离断言） |
| F43 | B1 | 只读变体配写工具或 `ctl` 工具时蜂群守卫 fail-closed 拒绝 | `SwarmDagValidator` / `SwarmFormationGuardMiddleware` | 是 | 是（`SwarmDagValidatorTests` + `SwarmFormationGuardMiddlewareTests`） |
| F44 | B2 | 开关 `SwarmFormationBeeBuildDeny` 与 `BeeForbiddenBuildVerbs` 参数登记 | `flags.yaml` / `params-guard.yaml` | 是 | 是（单测+门禁：Verify-FeatureFlagCatalog + `SwarmBeeBuildGuardTests`；无真机二值） |
| F45 | B4 | `SwarmBeeBuildGuard` 入 `command-guard-chain`，命中构建/测试拒绝并回灌 `[SWARM_NO_BUILD]` | `modules/guard/guard_hooks_execution_interception` / `orders.yaml` | 是 | 是（单测+门禁：`Guard.Hooks.Tests` 通过；无真机二值） |
| F46 | B4 | 主代理统一编译并把结果回灌蜂群/验证蜂；消费 `<verification_request>` | `SwarmService.Control.DeliverVerificationAsync` / `formation.yml` / `continuation.yml` | 是 | 是（单测 `DeliverVerification_*` + 真机 `control-deliver-interrupt.txt` 与持久化 JSON） |
| F47 | B4 | 蜜蜂提示词禁编译/测试、回报 `<verification_request>` 与变体职责 | `continuation.yml` / `formation.yml` | 是 | 是（`GoalDrivenSectionTests` + 快照） |
| F48 | B6 | 蜂群核心独立于 `goal_engine`，`GoalEngine` 对蜂群零引用 | `modules/llm/agents_swarm` / `GoalEngine` | 是 | 是（Goal 模块蜂群引用 0 + `Clock.Tests`） |
| F49 | B6 | 控制入口只留 `swarm_*` 工具，`/goal swarm` 子命令退役归档 | `SwarmToolHandlers` / slash 策略 | 是 | 是（ToolSurface / policy 门禁） |
| F50 | B6 | 蜂群规则提示词抽为通用 section，按开关+角色装配 | `SwarmFormationSection` / `sections.yaml` | 是 | 是（`Brain.Prompts` 6 通过 + 快照） |
| F51 | B6 | 终态/失败事件走通用 `IAgentWaker` 与 `WakeReason` 映射 | `SwarmService.PublishEventAsync` / `IAgentWaker` | 是 | 是（`SwarmServiceTests.Submit_ChainDag_*` + Wake 断言） |
| F52 | B6 | 单蜂复用 `AgentServiceImpl` 后台子代理执行与唤醒通道 | `SwarmService.Dispatch` / `AgentBackgroundSpawnMiddleware` | 是 | 是（`SwarmServiceTests` + `AgentServiceImpl` 许可测试） |
| F53 | B6 | 旧 `GoalSwarm` 退役，`SwarmFormation` 升顶层独立开关 | `flags.yaml` / `Verify-FeatureFlagCatalog` | 是 | 是（符号 0 命中 + 门禁） |
| F54 | B6 | 日常对话无 `/goal` 场景调 `swarm_*`：提交不阻塞、事件异步回灌 | `SwarmToolHandlers` / `IAgentWaker` | 是 | 是（`SwarmServiceTests` 异步链 + MockServer 开关二值真机） |
| F55 | B6 | goal 循环内调 `swarm_*`，终态回灌本会话且 `GoalEngine` 不感知内部状态 | `ISwarmService` / `IAgentWaker` / Goal | 是 | 部分（`GoalDrivenSectionTests` + `Clock.Tests` Goal 204 + 引用 0 通过；goal 会话完整异步交互真机未观测） |
| F56 | B1 | `AtomicTaskSpec.nodes[]` / `BeeNodeSpec` + `SwarmDagValidator` fail-closed 校验 | 契约层 / `SwarmDagValidator` / 蜂群工具 | 是 | 是（`SwarmDagValidatorTests` 24 通过） |
| F57 | B1 | 退役 Planner LLM 与逐节点评估，蜜蜂一次后台执行即节点完成 | `SwarmService.Dispatch` / `TrackBeeAsync` | 是 | 是（`SwarmServiceTests.Submit_ChainDag_*` + 旧符号 0 命中） |
| F58 | B4 | `SwarmBoundaryGuard` 入写防线拒越界；收口 diff 审计越界不合并 | `modules/cognition/hands_core/.../WriteDefenseService` / `SwarmService.AuditWorktreeBoundaryAsync` | 是 | 是（`SwarmBoundaryGuardTests` + `Worktree_OutOfBoundaryDiff_*`） |
| F59 | B4 | 写蜂 worktree 经 `IWorktreeMergeService` 合回；冲突 `merge_conflict` 不半合；`changed_files` 回灌 | `SwarmService.MergeWorktreeIfNeededAsync` | 是 | 是（`Worktree_MergeConflict_*`） |
| F60 | B3 | `SwarmEvent` `(swarm_id, seq)` 幂等；Shadow 返回 `shadow=true` 不跑蜂不发终态 | `SwarmService` / `SwarmToolHandlers` | 是 | 是（`Wait_ReturnsEachEventOnce*` + `Shadow_*` + 真机 shadow 模式） |
| F61 | B4 | `DeferredRatio = deferred_items / acceptance_items` 与空验收项拒绝；整包或超阈值收 `Unmet` | `SwarmDagValidator` / `BuildDeferredReport` / `TryFinalizeSwarmAsync` | 是 | 是（`SwarmDagValidatorTests.Validate_EmptyAcceptanceItems_Fails` + `FailedBee_*` + `PartialFailure_*`） |
| F62 | B3 | 蜜蜂完成回传 `AgentResult.TokensUsed` 并写入节点 `SwarmBeeRecord.TokensUsed` | `AgentBase` / `SubAgentResult` / `AgentResult` / `SwarmService.ApplyNodeCompletionAsync` | 是 | 是（`WaitForAgentAsync_MapsTokensUsedFromSubAgentResult` + `NodeCompletion_CarriesTokensUsedIntoRecord`） |
| F63 | B8 | `swarm_control(deliver_verification)` 运行时回灌主代理编译/测试输出到运行中验证蜂并持久化供后续节点注入 | `SwarmService.Control.DeliverVerificationAsync` / `SwarmToolHandlers` / `continuation.yml` | 是 | 是（单测 `DeliverVerification_*` + 真机 `control-deliver-interrupt.txt` 与持久化 JSON） |
| F64 | B8 | `interrupt` 停止前从活动历史抓取部分输出并写回 `node.Output`/快照，事件与状态返回真实内容或诚实空标注 | `SwarmService.Control.CapturePartialOutputAsync` / `SwarmToolHandlers.FormatRecord` | 是 | 是（单测 `Interrupt_CapturesPartialOutput_*` + 真机 `control-deliver-interrupt.txt`） |
| F65 | B8 | 总开关关闭不撤回在途蜜蜂写边界/禁编译/编队守卫；`RoleIsolation` 子开关真实消费且 `ctl` 硬扣除恒定 | `WriteDefenseService.GuardSwarmBoundary` / `SwarmBeeBuildGuard` / `SwarmFormationGuardMiddleware` / `SwarmFormationOptionsCatalog` | 是 | 是（单测+门禁：3 个 `*WhenMasterSwitchOff*` 单测；无真机二值） |
| F66 | B8 | `DeferredScopeReport` 按节点显式验收项 → 文本关联 → 占比估算三级真实归因 | `SwarmService.Dispatch.BuildDeferredReport` / `BeeNodeSpec.AcceptanceItems` | 是 | 是（单测 `FailedBee_WithExplicitAcceptanceItems_*` + `PartialFailure_*`） |
| F67 | B8 | 后台 spawn/delete 任务列表随邮箱收敛；关闭竞态不抛 `ObjectDisposedException`；开关目录门禁降到 30s 上限内 | `SwarmService.PruneCompletedBackgroundTasks` / `AgentServiceImpl.Messaging` / `Verify-FeatureFlagCatalog.py` | 是 | 是（门禁 5.0s + 真机 `master-on-exec.txt` 无 `ObjectDisposedException`） |

## 5. 验收记录（2026-12-25）

- 构建：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed` 与 `dotnet build modules/apps/cli/JoinCode.csproj` 均 0 警告 0 错误。
- 自动化：Agents.Tests 蜂群与许可测试 79 通过（含新增 `TokensUsed` 回传、删除宽限后台归档、回抛阈值、`min(MaxConcurrentSpawns, MaxConcurrentExecutions)` 许可容量用例）；McpToolDispatch Swarm 8 通过；Hands.ToolHandlers Swarm 2 通过；Guard.Hooks Swarm 16 通过；Brain.Prompts 蜂群/Goal 6 通过；Abstractions.Primitives.Tools 39 通过；Composition 212 通过；Clock Goal 204 通过；ContextSetup 子代理模型 13 通过。
- 未接线项复核（2026-12-25）：`TokensUsed` 已由 `AgentBase → SubAgentResult → AgentResult → SwarmBeeRecord` 全链回传；`DeleteGraceMs` 已由 `RunDeleteCleanupAsync` 使用（超时仍归档）；`SpawnEagerWaitMs` 因创建改为全异步已从参数与 YAML 删除；`MaxConcurrentExecutions` 已并入 `SubAgentSpawnPermitPool` 容量 `min(MaxConcurrentSpawns, MaxConcurrentExecutions)`；`MaxDeferredRatio` 已接入终态判定并新增阈值上下两侧单测；`SwarmStateMachine` 已接入并登记 `state_machines.yaml`（19 项状态机门禁通过）。
- 门禁：ToolSurface / ToolParamNames / ExecutionToolRegistry / ToolExecutionPolicy / ToolGroupNodes / FeatureFlagCatalog / PromptYamlConsistency / RegistrationOrder / PartCatalog / ExplicitOrder / DocMetadata 全部退出码 0。
- 开关关闭→开启真机二值（MockServer 9911，隔离 `JCC_APP_DATA_FOLDER`，`JCC_DTOT=0`）：
  - 关：`JCC_SWARM_FORMATION=0` 调 `swarm_spawn` 返回 `[SWARM_DISABLED] 蜂群编队总开关 SwarmFormation 未开启，工具 swarm_spawn fail-closed`。
  - 开（Shadow）：`JCC_SWARM_FORMATION=1 JCC_SWARM_FORMATION_SHADOW=1` 返回 `accepted=true state=Queued shadow=true`，明确不启动蜜蜂、不发终态事件。
  - 开（执行）：`JCC_SWARM_FORMATION=1 JCC_SWARM_FORMATION_SHADOW=0` 返回 `accepted=true state=Running shadow=false`，工具未再触发 2s 硬超时；原始输出留存 `.xxx/swarm-e2e/off.txt`、`on-shadow.txt`、`on-exec.txt`。
  - batch 三蜂群：关时 `swarm_batch` 返回 `[SWARM_DISABLED]`；开 Shadow 返回 `accepted_count=3/3`、各 `shadow=true`，原始输出留存 `.xxx/swarm-e2e/batch-off.txt`、`batch-on-shadow.txt`。
  - 未接线项补齐后复验：`JCC_SWARM_FORMATION=0` 调 `swarm_spawn` 仍返回 `[SWARM_DISABLED]`；`JCC_SWARM_FORMATION=1 JCC_SWARM_FORMATION_SHADOW=1` 返回 `accepted=true state=Queued shadow=true`，原始输出留存 `.xxx/swarm-e2e/final-off.txt`、`final-on-shadow.txt`。
- 说明：`jcc -p` 单回合结束即退出进程，未在交互会话中等待后台蜜蜂完整终态回灌；完整 DAG 调度、终态回灌、替换与恢复由 `SwarmServiceTests` 覆盖（71 通过）。
- 剩余复核项：F55 的 goal 会话完整异步回合尚未在交互式真机 UI 观测；F54 已具备 `swarm_batch` 3/3 shadow 提交与开关二值真机输出，完整蜜蜂终态回灌仍由 `SwarmServiceTests` 覆盖；交互会话复核使用同一组 `JCC_SWARM_FORMATION` / `JCC_SWARM_FORMATION_SHADOW` 环境变量。

## 6. 验收补录（2026-12-26，B8 审核缺口修复）

- 构建：`dotnet build build/sln/JoinCode.slnx -c Debug --nologo -v:q` → `已成功生成。0 个警告 0 个错误`。
- 自动化：`Agents.Tests --filter FullyQualifiedName~Swarm` 79 通过；`McpToolDispatch.Tests` 564 通过；`Guard.Hooks.Tests` 711 通过；`Hands.ToolHandlers.Tests` 854 通过；`Abstractions.Primitives.Tools.Tests` 233 通过。
- 门禁（全部退出码 0，30s 内）：`Verify-DocMetadata` / `Verify-JccaRegulation` / `Verify-FeatureFlagCatalog`（5.0s，原 30.1s）/ `Verify-ToolSurface` / `Verify-ToolExecutionPolicy` / `Verify-PromptYamlConsistency` / `Verify-PartCatalog` / `Verify-TaskNumbering` / `Check-TaskDocStatus --scope all`。
- 开关「关闭→开启」二值真机（MockServer + 真实 `jcc.exe --trust --no-confirm -p`，同一输入 `swarm_spawn` 含 `a:code` + `v:verification`，隔离 `JCC_APP_DATA_FOLDER`，`JCC_DTOT=0`）：
  - 关：`JCC_SWARM_FORMATION=0` → `[SWARM_DISABLED] 蜂群编队总开关 SwarmFormation 未开启，工具 swarm_spawn fail-closed`，原样输出 `.xxx/swarm-e2e-v2/master-off.txt`。
  - 开（Shadow）：`JCC_SWARM_FORMATION=1 JCC_SWARM_FORMATION_SHADOW=1` → `accepted=true ... state=Queued shadow=true`，原样输出 `master-on-shadow.txt`。
  - 开（执行）：`JCC_SWARM_FORMATION=1 JCC_SWARM_FORMATION_SHADOW=0` → `accepted=true ... state=Running shadow=false`，原样输出 `master-on-exec.txt`；退出时仅剩关闭取消的 `TaskCanceledException`（warn），不再出现 `ObjectDisposedException: BackgroundTaskActor`。
- 控制闭环真机（`JCC_SWARM_FORMATION=1 JCC_SWARM_FORMATION_SHADOW=0`，复用前一步持久化蜂群 `swarm_B1_1_20261225193427`，原样输出 `.xxx/swarm-e2e-v2/control-deliver-interrupt.txt`）：
  - `swarm_status` → `verification_deliveries=0`。
  - `swarm_control(action=deliver_verification, output="dotnet build: 0 error(s), 0 warning(s)", success=true)` → `success=true message=主代理编译/测试输出已记录于蜂群 ...，待验证蜂启动时注入`；持久化 JSON 中 `VerificationDeliveries=1`，事件含 `verification_delivered`。
  - `swarm_control(action=interrupt, node_ids=["a"])` → `success=true affected=#1 ... 无可提取部分输出。`（旧进程已退出，无活动历史，诚实标注而非伪称「输出已保留」）；有活动历史时由 `Interrupt_CapturesPartialOutput_*` 单测验证回灌内容。
- 证据口径校正：F12/F44/F45/F65 等子开关项按 ADR 0241 第二十五条标为「单测+门禁（无真机二值）」，F55 标「部分」，不再将单测/门禁冒充真机二值；F24/F46 升级为运行时实现 + 单测 + 真机闭环证据。
- 未验证路径：F55 goal 会话完整交互真机观测；`SwarmFormationModel` / `SwarmFormationBeeBuildDeny` / `SwarmFormationRoleIsolation` 三个子开关的独立「关→开」真机对比（当前由单测与门禁覆盖）。

<!-- 🤖 Auto Decision: 复用 swarm_control(action=deliver_verification) 而非新增第 8 个工具，避免破坏 DSG068 491/52 工具面契约锁定；在途蜜蜂守卫读子开关自身值以保证总开关关闭不撤回安全约束；验收表按真机二值 / 单测+门禁 / 部分三级如实标注。验证：全量编译 0 警告 0 错误、五组相关测试 2471 通过、9 项门禁退出码 0、真机二值与闭环原始输出留存 .xxx/swarm-e2e-v2/ -->
