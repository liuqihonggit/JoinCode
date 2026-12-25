# 0252. 两层扁平后台蜂群编队架构

> 根因：现有 GoalSwarm 已是「主代理 → 蜂群 → 蜜蜂 DAG」扁平结构，但 GoalEngine 单目标单例（`StartViaPipelineAsync` 遇 Pursuing 拒绝）、`GoalSwarmCommand` 前台 `await` 阻塞主代理回合、无原子任务边界与不做部分回抛、卡死防护未接入蜂群、执行许可未统一、蜜蜂模型不可配，且 `RunAgentStreamAsync` 绕开 `_spawnPermits`。
> 触发条件：涉及「用户 → 主代理 → 蜂群（蜜蜂集合）」扁平编队、主代理分批全后台创建/删除蜂群、原子任务回抛、蜜蜂无派发权的改造时适用；同进程 .NET 宿主与 ADR 0048 / 0221 前提不成立时不机械套用。
> 有效期：2027-12-25（到期复审；条件变化即重估）

- 状态：accepted（2026-12-25）
- 关联：[ADR 0048](../security_concurrency/0048-subagent-concurrency-unified-config.md) · [ADR 0172](0172-execution-ownership-background.md) · [ADR 0221](0221-all-background-admission-and-bounded-wait-hook.md) · [DSG079](../../design/DSG079-嵌套后台蜂群架构多候选与实验设计.md) · [DSG080](../../design/DSG080-蜂群统一架构设计.md) · [TASK364](../../task/TASK364-嵌套后台蜂群重构分批计划.md) · [TASK365](../../task/TASK365-蜂群编队提示词攻略.md)

## 1. 决策

### 1.1 两档角色，蜂群是运行实例

```
用户 → 主代理（唯一有派发权，Coordinator）
         ├─ 蜂群 A 运行实例：[蜜蜂 a1, b1, c1]
         └─ 蜂群 B 运行实例：[蜜蜂 a2, b2, c2]
```

- 只有两档角色：主代理有派发权，蜜蜂无派发权且为叶子。**不设子代理 LLM 层，不递归**；蜂群由 `ISwarmService`（L2 `modules/llm/agents_swarm`）的确定性 DAG 校验与调度驱动，是运行实例不是角色。
- 主代理把复杂任务拆为原子子任务，每个子任务 = 一个蜂群，边界由 `AtomicTaskSpec`（`scope_items`/`boundaries`/`depends_on`/`acceptance_items`/`out_of_scope`/`model`/`variant`/`nodes`）固定；其中 `nodes[]` 是主代理直接给出的 1–6 个 `BeeNodeSpec`（`id`/`objective`/`verification`/`depends_on`/`variant`/`model?`/`allowed_paths?`），蜂群只做确定性校验（`SwarmDagValidator`，fail-closed），不调用 Planner LLM，也不做逐节点评估 LLM。**任务常为级联链**：主代理按边界分批派发，同批只放互不依赖、边界（文件/项目/文档）互不相交的子任务；依赖前一批产物的子任务等前一批回灌后再派。同批各蜂群独立并行、独立收口，批次之间由回灌事件串接，不是同步屏障。

### 1.2 边界约束（防越位）

`AtomicTaskSpec.boundaries` 固定三类边界，随蜂群注入每个蜜蜂节点上下文：**文件边界** `allowedPaths` / `forbiddenPaths`（默认 `docs/**`、`resources/**`、`Directory.Build.props`、`.gitignore` 禁改）；**项目边界** `project`（只改指定 `.csproj` 及源码，不跨项目改引用与构建配置）；**文档边界** `docs`（默认只读，ADR 与 `docs/implemented/` 不交蜜蜂）。主代理下发前须校验同批蜂群 `allowedPaths` 互不相交；蜜蜂越界不硬改，以 `DeferredScopeReport` 回抛并附建议边界调整。

### 1.3 权限：复用 `ctl` 扣除

`ToolPermissionsManifest` 已把 46 个 `ctl` 工具并入子代理拒绝集合（含 `agent`/`fork`/`subagent_control`/`plan_agent`）。增量仅三点：新蜂群控制工具（`swarm_spawn`/`swarm_batch`/`swarm_delete`/`swarm_list`/`swarm_status`/`swarm_control`/`swarm_wait`，共 7 个）登记入 `ctl`；`swarm_node_prompt` 明写蜜蜂无派发权；`SpawnSubAgentAsync` 保留 `IsCtl` 兜底 fail-closed 并记审计日志。不新造权限体系。

### 1.4 不做部分与越界回抛

蜂群终态汇总把未达成项、`outOfScope` 项与边界外项结构化为 `DeferredScopeReport { SwarmId, ScopeItem, Reason, Evidence, SuggestedOwner, BoundarySuggestion, CompletedScopeItems }`，经 `IAgentWaker` 一层投递主代理，由其决定「自己做 / 另起蜂群（重写边界）/ 放弃」，不自动再派发。`scope` 内整包回抛或 `DeferredRatio > MaxDeferredRatio` 收口 `Unmet`。前一批有蜂群 `Unmet` 且后一批依赖它时，主代理不得继续派后一批。主代理默认保留自理权：只有能并行、边界独立、可独立验收的子任务才派蜂群，串行短修自行处理（不为派而派）。

### 1.5 单蜂级等待、打断回灌与即时替换

- `swarm_wait`（control 工具，单泵有界）：可指定蜂群与蜜蜂，返回事件或 `pending`，对齐 ADR 0221 的 `tool_task_wait`，不无界等待。
- `swarm_control` 增 `interrupt`：停止前从 `IAgentService.GetAgentActivityHistoryAsync` 抓取已产出的内容流/工具结果写回 `SwarmBeeRecord.Output` 与快照，再把部分输出作为 `bee_interrupted` 事件（及 `swarm_control` 返回值、`swarm_status` 的 `output` 字段）立即回灌主代理；无可提取输出时诚实标注「无可提取部分输出」。`stop` 仍保留快照待重启，二者语义分开。
- `swarm_control` 增 `replace`：只替换一只蜜蜂（同一边界、注入失败原因与原快照摘要），同群其他蜜蜂不受影响；单蜂 `Failed`/`Interrupted` 不再直接把整群判 `Unmet`，由主代理选择 `replace` 或放弃。

### 1.6 独立能力 `ISwarmService`，不新建控制面

- 控制工具只向 `ISwarmService` 的单写者邮箱投命令并立即返回 `swarmId`/`accepted`，不等 reply；后台串行处理状态迁移不阻塞主代理回合，也不阻塞各蜂群并行执行。
- 蜂群状态按 `SwarmId` 独立持久化（不进 `GoalState`，`GoalEngine`/`GoalState` 对蜂群零引用）；`ISwarmService` 契约在契约层 L0，实现放 `modules/llm/agents_swarm`（`Agents.Swarm.csproj`，L2 应用层，不新建项目），内部单写者邮箱持有状态，不新建 `SwarmRegistryActor`。
- 复用现有基建：`PermitPool` + `SubAgentConcurrencyOptions` 统一取执行许可，`IAgentWaker` 回灌事件，`IWorktreeMergeService` 合并写蜂 worktree，快照存储与恢复复用既有持久化；`GoalSwarmPlanner` 的 LLM 规划调用与逐节点 `EvaluateObjectiveAsync` 评估调用退役，只保留确定性 `SwarmDagValidator`。
- 新增仅限：`AtomicTaskSpec`、`BeeNodeSpec`、`DeferredScopeReport`、`SwarmEvent` 契约值对象；`SwarmDagValidator`；终态汇总与回抛逻辑；蜂群控制工具与准入参数。不新建独立 Runner、BatchPlanner、独立状态机框架或第二套后台通道。

### 1.7 护栏与开关

| 护栏 | 参数 | 默认 |
|---|---|---|
| 活跃蜂群数 | `SwarmFormation.MaxActiveSwarms` | 8 |
| 单蜂群蜜蜂数 | `SwarmFormation.MaxBeesPerSwarm` | 6 |
| 全局并发 | `PermitPool` + `SubAgentConcurrencyOptions` | 沿用 ADR 0048 |
| 快照保留窗口 | `SwarmFormation.SnapshotKeepRounds` | 4 |
| 回抛上限 | `SwarmFormation.MaxDeferredRatio` | 0.5 |

峰值并发静态为 `min(MaxActiveSwarms × MaxBeesPerSwarm, PermitPool)`；容量超限 fail-closed 拒绝新蜂群准入。

- **不设每蜂轮次上限、任务级超时或调度层预算硬闸**：轮次与时长不等于失败，接近完成的蜜蜂不得被调度器切断；成本配额由外部账号系统处理，配额耗尽表现为 LLM 基础设施错误事件，蜜蜂带快照收口，主代理可稍后重派或补蜂。`SnapshotKeepRounds` 只裁剪续跑快照体积，不终止执行。
- 卡死防护沿用 [ADR 0106](../data_core_selection/0106-subagent-stall-defense-in-depth.md) 的 L2/L3/L4（`InformationEntropyGuardian` + ADR 0054 死循环干预、`SubAgentIdleDetector` 无输出检测 → 注入催促/`Resume` → 渐进压缩），工具级挂起沿用 L1 `AbsoluteTimeoutMiddleware`；蜂群只把检测结果映射为 `bee_stalled` 事件回灌主代理，由主代理决定 `interrupt`/`replace`/继续，不自动杀。

开关链：`SwarmFormation`（独立总开关，不再挂在 `GoalSwarm` 之下，日常对话与 goal 共用；默认 false，fail_safe=false）→ 子开关 `SwarmFormationShadow`（true，只规划不执行）、`SwarmFormationRoleIsolation`（true，控制编队审计与 `DeniedTools` 注入）、`SwarmFormationBeeBuildDeny`（true，禁编译守卫）、`SwarmFormationModel`（false）；总开关只控制工具面与新建蜂群准入，**关闭不撤回在途蜜蜂的写边界、禁编译与编队守卫**（子开关读自身值，`ctl` 硬扣除恒定）；旧 `GoalSwarm` 退役为兼容门，仅守旧 `GoalEngine.Swarm` 路径，B6 归档。删除按「标记 `Deleting` → 后台取消蜜蜂 CTS、回收 worktree → 归档 `.xxx/`」执行，不影响同批其他蜂群。蜜蜂模型由 `SwarmNodeState.Model` / `SwarmSpawnRequest.Model` 透传到 `AgentSpawnOptions.Model`，优先级沿用 `ResolveSubagentModel`，同步修订 `coordinator.yml:32` 的模型禁令。

### 1.8 蜜蜂不得编译，编译权归主代理

- 蜂群提示词明写：所有蜜蜂（含研究蜂、验证蜂）**不得执行任何编译/构建/测试命令**；需要构建验证时在结果中写 `<verification_request>`（命令 + 原因），由主代理决定何时编译。
- 现有 `ShellBuildInterceptMiddleware` + `BuildQueueService` + `CrossProcessBuildLock` 只把编译**串行化**，不足以当拒绝：`BuildCommandDetector.cs:22-24` 只识别 `dotnet build/test/publish/msbuild` 与包装器（`dotnet run` 不在内，非 .NET 构建如 npm/cargo/go/make/tsc 更不在内）；超时返回 `queued` 后蜜蜂可重试造成队列堆积；更根本的是蜜蜂改的是未合并的隔离工作树，编译半成品不具验收意义，串行只把内存峰值延后而不会消除。构建队列保留为**最后防线**与主代理编译通道。
- 硬边界：新增命令守卫 `SwarmBeeBuildGuard` 挂入 `command-guard-chain`（顺序由 `profiles/*.yaml` 声明），`role=swarm-bee` 命中构建/测试命令即拒绝，回灌 `[SWARM_NO_BUILD]`（含 reason 与 next）；复用 `BuildCommandDetector`，并把非 .NET 构建动词放 YAML `SwarmFormation.BeeForbiddenBuildVerbs`（主代理通用，不写死 dotnet）。
- 主代理是唯一编译源：一批蜜蜂完成并合并边界后统一编译（走既有构建队列），经 `swarm_control(action=deliver_verification, output, success, commands)` 回灌：运行中验证蜂由 `SendMessageToAgentAsync` 收到 `<verification_delivery>` 消息，输出同时持久化于 `SwarmRecord.VerificationDeliveries` 供后续验证蜂在 `Verification Deliveries` 节点上下文消费，并发 `verification_delivered` 事件。**编译/测试失败由主代理自己修**（错误输出已在其手中，定位→改→重编译是串行短回路，转派蜜蜂只会多一轮往返且蜜蜂没有编译证据）；仅当修复本身是边界清晰、可独立验收的原子子任务时才派 `code` 蜂，并在 spec 写明错误摘要与复现命令。
- 主代理保留自理权：蜂群只是并行化手段——能并行、边界互不相交、可独立验收才派；串行短回路（修编译/测试错误、单点补丁、改配置、查一次文件）主代理自己做。
- 开关 `SwarmFormationBeeBuildDeny`（默认 true，fail_safe=true）：仅控守卫与审计，关闭回到旧行为（旧行为仍有构建队列，不放开权限边界）。

### 1.9 蜜蜂专长：写蜂 / 研究蜂 / 验证蜂（第一版全做）

- `AtomicTaskSpec.variant` 可选，默认 `code`；节点可用 `BeeNodeSpec.variant` 覆盖。第一版支持四类，全部复用现有 `ExecutorVariant`，**不新增枚举值**：`code`（写蜂，按边界改代码）、`search`/`explore`（研究蜂，只读检索与探索）、`verification`（验证蜂，只读核对）。
- 工具与档案：按变体选现有 `AgentRoleProfile`（`AgentRoleProfileRegistry.cs:278-345`）——`Search` 无 Bash 无写；`Explore`/`Verification` 有 Bash 但为只读，写工具在 `DisallowedTools`。只读变体若被配置写工具或 `ctl` 工具，蜂群守卫 fail-closed 拒绝（配置错误不得静默放行）。
- **只读不建 worktree**：`WorktreeDecisionPolicy.cs:16` 现把 `Verification` 列为 worktree 候选，与蜂群语义冲突；蜂群上下文内 `search`/`explore`/`verification` 一律 `AgentIsolationMode.None`（仅蜂群上下文生效，不影响其他 `Verification` 代理）。
- 职责边界：写蜂只改 `allowedPaths` 内文件；研究蜂只读、产出结论与引用证据（文件:行）；验证蜂只读核对 `acceptance`、边界与 diff，消费主代理的编译/测试结果，输出 `PASS/FAIL` + 证据 + 必要时的 `<verification_request>`。
- **验证蜂按需派**：主代理合并批后自己核对 `acceptance` 与 diff（它已持有编译/测试输出与 diff，串行核对即可）；只有验证量大、耗时长或需与下一批并行时才派 `verification` 蜂，不默认每批派一只。
- 计数与并发：变体不改变容量上界（仍 `min(MaxActiveSwarms × MaxBeesPerSwarm, PermitPool)`）；只读蜂不占 worktree 与写锁。

### 1.10 能力归属：蜂群独立成能力，chat 与 goal 只做驱动

- **两个正交轴：goal 管调度，蜂群管执行**：goal 是控制环（目标推进、判停、收口——「何时做、何时停、算不算完成」）；蜂群是执行原语（把 N 个边界独立的原子任务并行跑完并回灌——「一批活怎么并行干完」）。`SwarmFormation` 是面向「主代理」的能力，不依赖目标循环、评估器、`GoalState`，没有 goal 也成立。
- **goal 期间与日常对话都可触发蜂群**：chat 主代理回合与 goal 主代理循环是同一组 `swarm_*` 工具的并列调用方——goal 某一轮需要并行时，主代理随时 `swarm_spawn`/`swarm_batch`，蜂群后台跑完把终态与 `DeferredScopeReport` 作为上下文回灌该 goal 会话。「goal 对蜂群零引用」仅指 `GoalEngine`/`GoalState` 代码不引用蜂群、不持有蜂群状态，不是禁止 goal 会话使用蜂群；把蜂群状态挂在 `GoalEngine._run.State` 是当前重叠的根因，须改为独立 `ISwarmService` + 按 `SwarmId` 的独立存储。
- **日常对话即可用**：事件回灌复用既有 `IAgentWaker`（按 `SessionId` 投递，`WakeReason.AgentCompleted/AgentFailed` 已服务后台子代理，会话空闲时开一轮、忙时轮内注入）；不引入 goal 循环即可接收蜂群终态与 `DeferredScopeReport`。蜂群是「批量化、带边界与状态的后台子代理」——单只蜜蜂复用 `AgentBackgroundSpawnMiddleware` 同一后台执行与唤醒通道，不再新建第二套后台机制。
- **提示词按能力装配**：蜂群规则段从 `goal_driven.yml` / `continuation.yml` 的 goal 模板抽出为通用 section，由 `SwarmFormation` 开关 + 角色装配，chat 与 goal 共用；goal 模板只留「目标—评估—续跑」，不再内嵌蜂群规则。
- **迁移归属**：`GoalEngine.Swarm.cs` / `GoalEngine.SwarmControl.cs` / `GoalSwarmCommand.cs` 从 `modules/storage/clock/goal/core/goal_engine/` 与 `modules/composition/slash/brain/task/` 移出/归档，蜂群实现复用 `modules/llm/agents_swarm`（`Agents.Swarm.csproj`，L2）；`GoalSwarmPlanner` 的 LLM 规划调用与 eval 退役，只保留确定性 DAG 校验器；`/goal swarm` 子命令退役；goal 只保留目标循环与评估器。
- **清理**：移除 `IGoalEngine` / `GoalState` 上的蜂群成员与 `/goal swarm` 入口，`GoalState` 回到「单目标运行态」；旧 `GoalSwarm` 开关与旧路径归档 `.xxx/*.del`。

## 2. 分层

契约层新增上述值对象、`ISwarmService`（按 `SwarmId` 的提交/查询/等待/打断/替换/删除）与 `SwarmFormationOptions`；能力层 L2 是 `modules/llm/agents_swarm` 承载的独立蜂群能力（`SwarmDagValidator` + DAG 调度 + 终态汇总，**不再由 `GoalEngine` 承载**，不新建项目）；应用层为 spawn 守卫、写路径守卫（`write-defense-chain`）、编译守卫（`command-guard-chain`）与权限回调；基础设施层为 worktree/LLM 适配/持久化/`IAgentWaker`/`IWorktreeMergeService`；宿主层为 `swarm_*` 工具处理器与 YAML 装配。调用方（chat 主代理回合、goal 主代理循环）只依赖 `ISwarmService` 与工具面。共享状态走 Actor 单写者邮箱或不可变快照 + CAS，生产零显式锁。

## 3. 否决的方案

两档扁平是唯一采纳方案；递归树（并发随深度复合增长、对话历史失控）、三角色（子代理没收派发权后与蜜蜂仅差内部编排，而 Planner/调度器已承担）、独立 `SwarmRegistryActor`/`SwarmRunner`/`SwarmBatchPlanner`（重复现有命令通道与 DAG 调度）、纯提示词约束蜜蜂（软约束）、每蜂群独立子进程（跨进程注册表/权限/账本全需重做）、**把蜂群挂在 `GoalEngine`/`GoalState` 上（日常对话无法使用，且能力与目标循环耦合）**均否决。详见 [DSG079](../../design/DSG079-嵌套后台蜂群架构多候选与实验设计.md)。
