# TASK364 — 两层扁平后台蜂群编队的分批补全计划

<!-- TASK-STATUS
status: proposed
evidence: 无
updated: 2026-12-25
-->

- 状态：proposed（待实施，2026-12-25）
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
| B7 清理与收口 | 归档废弃分支/提示词/测试至 `.xxx/*.del` 并修引用（含 `GoalEngine.Swarm*` 旧文件、`GoalSwarmPlanner` 规划提示词、`/goal swarm` 入口、`GoalSwarm` 开关）；同步 README 计数、转 implemented 后登记 `doc_metadata.yaml` | 逐项验收表 F01–F61 全为「是」；`GoalEngine` 无蜂群引用；构建 0 警告；门禁与二值证据齐备 |

## 3. 开关与参数（B0 登记）

| key | env | 默认 | fail_safe | parent |
|---|---|---|---|---|
| `SwarmFormation` | `JCC_SWARM_FORMATION` | false | false | —（顶层总开关，chat 与 goal 共用） |
| `SwarmFormationShadow` | `JCC_SWARM_FORMATION_SHADOW` | true | true | `SwarmFormation` |
| `SwarmFormationRoleIsolation` | `JCC_SWARM_FORMATION_ROLE_ISOLATION` | true | true | `SwarmFormation` |
| `SwarmFormationBeeBuildDeny` | `JCC_SWARM_FORMATION_BEE_BUILD_DENY` | true | true | `SwarmFormation` |
| `SwarmFormationModel` | `JCC_SWARM_FORMATION_MODEL` | false | false | `SwarmFormation` |

旧 `GoalSwarm` 退役为兼容门（仅守旧 `GoalEngine.Swarm` 路径），B7 归档；蜂群能力不再要求 `GoalLoop` 开启。

参数（`params-llm.yaml` / `params-guard.yaml`）：`MaxActiveSwarms=8`、`MaxBeesPerSwarm=6`、`SnapshotKeepRounds=4`、`MaxDeferredRatio=0.5`、`CommandChannelCapacity=64`、`SpawnEagerWaitMs=50`、`DeleteGraceMs=5000`、`BeeForbiddenBuildVerbs`（非 .NET 构建动词 YAML 表，默认含 `npm/pnpm/yarn run build`、`cargo build`、`go build`、`make`、`tsc`、`msbuild.exe`）。不登记轮次上限、任务级超时与调度层预算硬闸（配额由外部账号系统处理）。

## 4. 四列验收表（逐项功能）

每项调整单独一行，`已实现` / `已验收` 两列缺一不得交付；每项按 ADR 0241 第二十五条做同一输入「开关关→开」二值真机验收，留存两次原始输出、日志 JSONL、截图/键鼠记录与差异，只跑一侧判未验收。

| 编号 | 批 | 调整功能（基建实现） | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|---|
| F01 | B0 | 执行许可统一经 `PermitPool`/`SubAgentConcurrencyOptions` | `GoalEngine.Runtime` / `AgentCoordinator` | 否 | 未验收 |
| F02 | B0 | 接入 ADR 0106 L2 卡死检测（`InformationEntropyGuardian` / `SubAgentIdleDetector`）并映射 `bee_stalled` 事件 | `GoalEngine.Swarm` / ADR 0106 检测器 | 否 | 未验收 |
| F03 | B0 | L3 干预与 L4 渐进压缩在蜂群节点生效（注入催促 / `Resume` / 压缩），默认不杀任务 | Agent 生命周期 / `LoopInterventionMiddleware` | 否 | 未验收 |
| F04 | B0 | 快照保留窗口裁剪 `SnapshotKeepRounds=4`（只限快照体积，不终止执行） | `GoalEngine.Swarm` / 快照存储 | 否 | 未验收 |
| F05 | B0 | 异常级联取消在途节点 CTS（`FailGoalLoopAsync` → `CancelAllSwarmNodeOperations`） | `GoalEngine.Runtime` / `GoalEngine.Swarm` | 否 | 未验收 |
| F06 | B0 | 权限 pending 回调超时清理 | `SwarmPermissionCallbackService` | 否 | 未验收 |
| F07 | B0 | 权限消息路由超时捕获（去 fire-and-forget 静默丢） | `SwarmPermissionMessageRouter` | 否 | 未验收 |
| F08 | B0 | 不设调度层预算硬闸：配额由外部账号系统处理，配额耗尽按 LLM 基础设施错误事件回灌主代理 | `GoalEngine.Runtime` / `IAgentWaker` | 否 | 未验收 |
| F09 | B1 | 蜂群默认 `Model` 字段 | `SwarmSpawnRequest` / `GoalSwarmCommand` | 否 | 未验收 |
| F10 | B1 | 蜜蜂节点 `Model` 字段 | `SwarmNodeState` / `GoalSwarmNodeJson` / `GoalSwarmPlanner` | 否 | 未验收 |
| F11 | B1 | `Model` 透传 `AgentSpawnOptions.Model`，优先级沿用 `ResolveSubagentModel` | `GoalEngine.Runtime` / `ContextSetupMiddleware` | 否 | 未验收 |
| F12 | B1 | 开关 `SwarmFormationModel` + 修订 `coordinator.yml:32` 模型禁令 | `coordinator.yml` / 特征开关 | 否 | 未验收 |
| F13 | B2 | 抽出 `ISwarmService` 契约与按 `SwarmId` 的独立状态存储；`GoalState` 去除蜂群成员 | 契约层 / 蜂群核心 / `GoalState` | 否 | 未验收 |
| F14 | B2 | `StartViaPipelineAsync` 准入改按 `SwarmId`（去除 Pursuing 单例拒绝） | `GoalEngine.Commands` | 否 | 未验收 |
| F15 | B2 | 多蜂群状态持久化与持久化超时 | `GoalEngine` / 持久化层 | 否 | 未验收 |
| F16 | B2 | 蜂群控制工具（`swarm_spawn`/`swarm_batch`/`swarm_delete`/`swarm_list`/`swarm_status`/`swarm_control`/`swarm_wait`）登记入 `ctl` | `ToolPermissionsManifest` / `tool_permissions.yaml` | 否 | 未验收 |
| F17 | B2 | 蜜蜂拒绝集合扩充 + `IsCtl` 兜底 fail-closed + 审计日志 | `SpawnSubAgentAsync` / 权限层 | 否 | 未验收 |
| F18 | B2 | 活跃蜂群上限 `MaxActiveSwarms=8` fail-closed | 准入校验 | 否 | 未验收 |
| F19 | B2 | 开关链 `SwarmFormation` / `SwarmFormationShadow` / `SwarmFormationRoleIsolation` / `SwarmFormationBeeBuildDeny` 与参数登记 | `flags.yaml` / `params-*.yaml` | 否 | 未验收 |
| F20 | B3 | 去前台 `await StartSwarmAsync`，控制命令只投 `_commandChannel` 立即返回句柄 | `GoalSwarmCommand` / `GoalEngine.Commands` | 否 | 未验收 |
| F21 | B3 | `swarm_spawn` / `swarm_batch` 非阻塞批量提交（批次非同步屏障） | 蜂群控制工具 / 主代理 | 否 | 未验收 |
| F22 | B3 | `swarm_list` / `swarm_status` 状态查询 | 蜂群控制工具 / 主代理 | 否 | 未验收 |
| F23 | B3 | `swarm_wait` 单泵有界等待（返回事件或 `pending`） | 蜂群控制工具 / ADR 0221 等待钩子 | 否 | 未验收 |
| F24 | B3 | `swarm_control(interrupt)` 取消单蜂当轮并立即回灌 `bee_interrupted`（含已产出 `Output` 与快照摘要） | `GoalEngine.SwarmControl` / `IAgentWaker` | 否 | 未验收 |
| F25 | B3 | `IAgentWaker` 回灌蜂群终态与事件事件通道 | `IAgentWaker` / 主代理会话 | 否 | 未验收 |
| F26 | B3 | 主代理提示词（级联批次、边界下发、提交即结束不 await/不轮询、回抛四分支） | `goal_driven.yml` | 否 | 未验收 |
| F27 | B4 | `AtomicTaskSpec` 值对象（`scope`/`boundaries`/`dependsOn`/`acceptance`/`outOfScope`/`model`/`variant`） | 契约层 / 蜂群工具 / `GoalEngine` | 否 | 未验收 |
| F28 | B4 | `DeferredScopeReport` 值对象（含 `BoundarySuggestion`） | 契约层 / 终态汇总 | 否 | 未验收 |
| F29 | B4 | 三类边界（文件/项目/文档）注入蜜蜂节点上下文 | `continuation.yml` / `swarm_node_prompt` | 否 | 未验收 |
| F30 | B4 | 同批蜂群 `allowedPaths` 有交集时 fail-closed 拒绝下发 | 主代理下发校验 | 否 | 未验收 |
| F31 | B4 | 级联 `dependsOn`/`batch` 校验：前批 `Unmet` 且后批依赖时不派后批 | 主代理下发校验 / `GoalEngine` | 否 | 未验收 |
| F32 | B4 | 终态汇总生成回抛报告经 `IAgentWaker` 回主代理；整包回抛或 `DeferredRatio > MaxDeferredRatio=0.5` 收口 `Unmet` | `GoalEngine.Swarm` / `IAgentWaker` | 否 | 未验收 |
| F33 | B4 | 蜜蜂提示词（无派发权明示、边界遵守、越界不硬改并结构化回报） | `continuation.yml` | 否 | 未验收 |
| F34 | B5 | `swarm_control(replace)` 同边界换蜂，注入失败原因与原快照摘要 | `GoalEngine.SwarmControl` | 否 | 未验收 |
| F35 | B5 | 单蜂 `Failed`/`Interrupted` 只发事件、不整群 `Unmet`；去按层 `Task.WhenAll` 阻塞观察 | `GoalEngine.Swarm` | 否 | 未验收 |
| F36 | B5 | `swarm_delete`（标记 `Deleting` → 后台取消 CTS、回收 worktree → 归档）不阻塞回合 | 蜂群控制工具 / `DisposeAsync` | 否 | 未验收 |
| F37 | B5 | `RehydrateAsync` 按蜂群恢复，孤儿蜜蜂收 `Unmet` | `GoalEngine` / 恢复层 | 否 | 未验收 |
| F38 | B7 | 废弃分支/提示词/测试归档 `.xxx/*.del` 并修引用（含 `GoalEngine.Swarm*` 旧文件、`/goal swarm`、`GoalSwarm` 开关） | 全仓引用 | 否 | 未验收 |
| F39 | B7 | 文档收口（README 计数、`doc_metadata.yaml`、转 implemented） | `docs/README.md` / `doc_metadata.yaml` | 否 | 未验收 |
| F40 | B1 | `AtomicTaskSpec.variant` 与 `SwarmNodeState.Variant`（`code`/`search`/`explore`/`verification`，默认 `code`，复用 `ExecutorVariant`） | 契约层 / `GoalSwarmPlanner` / 蜂群工具 | 否 | 未验收 |
| F41 | B1 | `Variant` 透传 spawn 并选对应 `AgentRoleProfile`（只读变体无写工具、无 `ctl`） | `GoalEngine.Runtime` / `AgentRoleProfileRegistry` / `ContextSetupMiddleware` | 否 | 未验收 |
| F42 | B1 | 只读变体（`search`/`explore`/`verification`）在蜂群上下文强制 `AgentIsolationMode.None`，不建 worktree（覆盖 `WorktreeDecisionPolicy.cs:16` 的 `Verification` 候选） | `WorktreeDecisionPolicy` / 蜂群上下文 | 否 | 未验收 |
| F43 | B1 | 只读变体被配写工具或 `ctl` 工具时蜂群守卫 fail-closed 拒绝 | 蜂群 spawn 守卫 | 否 | 未验收 |
| F44 | B2 | 开关 `SwarmFormationBeeBuildDeny`（默认 true，fail_safe=true）与 `BeeForbiddenBuildVerbs` 动词表登记 | `flags.yaml` / `params-guard.yaml` | 否 | 未验收 |
| F45 | B4 | `SwarmBeeBuildGuard` 命令守卫入 `command-guard-chain`：`role=swarm-bee` 命中构建/测试命令即拒绝并回灌 `[SWARM_NO_BUILD]`（复用 `BuildCommandDetector` + 通用动词表） | `guard_hooks/execution/interception` / `profiles/*.yaml` / `orders.yaml` | 否 | 未验收 |
| F46 | B4 | 主代理统一编译：合并批后编译并把结果回灌蜂群/验证蜂；消费 `<verification_request>`；编译/测试失败由主代理自理，不派蜂群修 | `goal_driven.yml` / `IAgentWaker` / `BuildQueueService` | 否 | 未验收 |
| F47 | B4 | 蜜蜂提示词：禁止编译/测试、需要验证回报 `<verification_request>`、三类变体职责段；验证蜂按需派（默认主代理自检） | `continuation.yml` / `goal_driven.yml` | 否 | 未验收 |
| F48 | B6 | 蜂群核心移出 `goal_engine`（`GoalEngine.Swarm.cs`/`SwarmControl.cs`/`GoalSwarmCommand.cs`/`GoalSwarmPlanner` → 复用 `modules/llm/agents_swarm`），`GoalEngine` 对蜂群零引用 | 蜂群核心 / `GoalEngine` | 否 | 未验收 |
| F49 | B6 | 控制入口只留 `swarm_*` 工具（`ctl`），`/goal swarm` 子命令退役归档 | 工具处理器 / `GoalSwarmCommand` | 否 | 未验收 |
| F50 | B6 | 蜂群规则提示词抽为通用 section，按 `SwarmFormation` + 角色装配（chat 与 goal 共用） | `PromptSection` / `goal_driven.yml` / `continuation.yml` | 否 | 未验收 |
| F51 | B6 | 终态/回抛/失败事件走通用 `IAgentWaker`（`WakeReason.AgentCompleted/AgentFailed`）：空闲开一轮、忙时轮内注入 | `IAgentWaker` / 蜂群核心 | 否 | 未验收 |
| F52 | B6 | 单蜂复用后台子代理执行与唤醒通道（`AgentBackgroundSpawnMiddleware`），不另造后台机制 | 蜂群核心 / `AgentServiceImpl` | 否 | 未验收 |
| F53 | B6 | 旧 `GoalSwarm` 退役为兼容门、`SwarmFormation` 升为顶层独立开关 | `flags.yaml` / `Verify-FeatureFlagCatalog` | 否 | 未验收 |
| F54 | B6 | 日常对话真机验收：无 `/goal` 场景 `swarm_batch` 提交 3 蜂群、主代理回合不阻塞、异步收到终态与回抛 | 真机 + 开关二值证据 | 否 | 未验收 |
| F55 | B6 | goal 会话触发蜂群真机验收：goal 循环内主代理调 `swarm_*` 触发蜂群，终态/回抛经 `IAgentWaker` 回灌本会话；`GoalEngine`/`GoalState` 不感知蜂群内部状态 | 真机 + 开关二值证据 | 否 | 未验收 |
| F56 | B1 | `AtomicTaskSpec.nodes[]` / `BeeNodeSpec` 契约 + `SwarmDagValidator` 确定性校验（环、重复 id、缺失依赖、只读变体写工具、验收项为空、同群无依赖写蜂路径相交均 fail-closed） | 契约层 / 蜂群能力 / 蜂群工具 | 否 | 未验收 |
| F57 | B1 | 退役 `GoalSwarmPlanner` 的 LLM 规划调用与逐节点 `EvaluateObjectiveAsync` 评估调用，蜜蜂 = 一次后台子代理执行，完成即节点完成 | `GoalSwarmPlanner` / 蜂群能力 / 后台子代理通道 | 否 | 未验收 |
| F58 | B4 | `SwarmBoundaryGuard` 入 `write-defense-chain`：写路径越界拒并回灌 `[BOUNDARY_DENIED]`；节点收口 `git diff --name-only HEAD` 审计越界文件不进合并 | 写守卫 / 蜂群能力 | 否 | 未验收 |
| F59 | B4 | 写蜂 worktree patch 由蜂群服务经 `IWorktreeMergeService` 合回主工作区；冲突节点 `Failed(merge_conflict)` 不半合；`changed_files` 写入节点结果与终态事件 | 蜂群能力 / worktree 合并 | 否 | 未验收 |
| F60 | B3 | `SwarmEvent` 契约 `(swarm_id, seq)` 幂等 + 同会话合并摘要经 `IAgentWaker` 投递；Shadow 模式返回 `shadow=true`，不跑蜂不发终态事件 | 蜂群能力 / `IAgentWaker` / 影子模式 | 否 | 未验收 |
| F61 | B4 | `DeferredRatio = deferred_items / acceptance_items` 口径与 0 条验收项准入拒绝；整包回抛或超 `MaxDeferredRatio` 收口 `Unmet` | 蜂群能力 / 终态汇总 | 否 | 未验收 |
