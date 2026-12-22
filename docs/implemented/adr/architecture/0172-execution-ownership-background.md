# ADR 0172: 执行权归后台 —— 工具与子代理域的终止权归还主代理

> 根因：现有模型是「前台/执行层持有执行权」。
> 触发条件：涉及「执行权归后台 —— 工具与子代理域的终止权归还主代理」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态: accepted（阶段 A：到期不杀 + 交权 + 完成唤醒 + 句柄送达；阶段 B：用户关闭回灌（引擎泵与 GUI 两条通道）；P4 fork/子代理默认后台；工具默认后台化由 [ADR 0173](../component_strategy/0173-tool-execution-semantics-registry.md) P5b 落地。未做：时长记忆、统一 list 视图）
- 日期: 2026-11-30
- 决策者: 用户（口径：默认全部后台；前台只展示；到期不自动杀，提示主代理决定；用户手动关闭也要提示主代理）
- **上游设计: [DSG054 §9「万物皆后台」](../../../proposed/design/DSG054-主会话后台化Ctrl+B设计.md)**（用户 2026-11-24 纠偏定稿：查询从第一刻就是有身份的 task，前台只是订阅视图，Ctrl+B 不 abort 不重跑）
- 关联: [ADR 0165](0165-everything-is-background-query-identity.md)（阶段 0 地基，已实现）、[ADR 0171](../../../proposed/adr/architecture/0171-background-event-wakeup-to-host.md)（后台事件回注宿主，已实现）、[ADR 0153](0153-tool-timeout-wake-host-decision.md)、[ADR 0106](../data_core_selection/0106-subagent-stall-defense-in-depth.md)、[ADR 0152](0152-session-tool-lifecycle-map.md)
- 影响面: `SessionToolMap` 到期语义、`AbsoluteTimeoutMiddleware`、`ForkOptions.RunInBackground` 默认值、`ISystemActuatorRegistry` 取消面、GUI/TUI 后台面板、`IAgentWaker`

## 0. 与既有设计的关系（不要重造）

**本 ADR 不提出新概念。** 「执行权归后台、前台只做投影」已经是 DSG054 §9 定下的模型，
查询域的地基已在 ADR 0165 阶段 0 落地（`queryId` 身份、`Interrupt(queryId)` 定向打断、
bridge 事件带 `queryId`、`ChatService`/`SessionController` 回合状态隔离）。

0172 只做**同一原则在另外两个域的补齐**，因为 0165 的覆盖面止于"查询"：

| 域 | 身份 | 后台化 | 到期决策 | 用户取消回灌主代理 |
|---|---|---|---|---|
| 查询（用户提交） | `queryId`（`q-*`） | ✅ 0165 阶段 0 | — | — |
| 子代理 | `agentId` + fork 任务 | ✅ 已等价（`AgentBackgroundSpawnMiddleware` + 面板/详情/停止） | ✅ 到期提示（`SubAgentExpired`，默认 15 分钟，只提示不终止） | ✅ 停止/取消回灌（引擎泵 + GUI） |
| 工具 | `taskId`（`local_bash_*`）/ `InstanceId`（`bash:<cmd>#<pid>`） | ⚠️ 部分（registry 有后台任务，`SessionToolMap` 另有一套 pid 跟踪） | ❌ 到点**自动杀**，主代理不知情 | ❌ 无 |

所以 0172 的净增量只有三件事：**①工具与子代理的"到期"变成给主代理的决策事件（而不是执行层抢先杀）②用户手动关闭走同一入口并把事件回灌主代理 ③两套工具身份（taskId / instanceId）桥接到一个可执行的终止面。**

## 背景

现有模型是「前台/执行层持有执行权」：

- 工具调用默认**同步**执行，宿主阻塞在 `await` 上；120s 由 `AbsoluteTimeoutMiddleware` 直接**杀掉进程**并返回续期引导。
- 工具还有一个 5min `KillThreshold`，`SessionToolMap` 监控循环到点**自动杀**（`KillAll`）。
- 子代理默认 `RunInBackground=false`，主代理同步等待其整个生命周期（`ForkExecutionMiddleware.cs:58`）；后台路径有面板/停止，但停止**不产生**给主代理的事件。
- `KillAll()` 在文档里是「session 结束兜底」，但**生产代码零调用**——当前没有"会话级收尾"。

这与 DSG054 §9 的模型直接冲突：模型要求"终止是决策"，而现状是"执行层到点直接杀"，主代理既不知情也没有手段。

## 决策

### 1. 到期语义：提示，不杀

到点行为从「杀掉进程」改为「交权 + 投递一条到期待决事件给主代理」：

```
<tool-expired>
工具 "bash:dotnet build" 已运行 200 秒（PID=8412，实例=bash:dotnet build#8412），越过阈值但**仍在运行**。
执行层不再自动终止，决定权在你：继续等（什么都不用做）/ 停止（shell_background_cancel）/ 换方案。
</tool-expired>
```

投递走 ADR 0171 的 `IAgentWaker`：运行中 → steer 邮箱；空闲 → 开一轮。
**不再自动杀**，但保留一条硬兜底（见 §4）。

关键不在于"提示"这三个字，而在于**提示语必须如实说"仍在运行"**：说成"已被终止"会诱导主代理重跑，
而编译这类任务重跑等于把已跑的进度清零，反而更贵（这正是本决策的直接动机）。

### 2. 用户手动关闭 = 一次"主代理可感知的取消"

前台点"关闭"不是直接 `Process.Kill`，而是：

1. 走同一个终止入口（`ISystemActuatorRegistry.CancelTaskAsync` / `IAgentService.StopAgentAsync`）；
2. 成功后投递 `<background-cancelled by="user" ...>` 给主代理（同 §1 的投递通道）；
3. 主代理据此更新计划，而不是继续等一个已经不存在的任务。

这条把「用户的动作」与「主代理的认知」显式对齐 —— 否则用户点了关闭，主代理还在等，就是一次悬空等待。
TUI 后台面板的 `x` 停止、GUI 的停止按钮都接这一个入口。

### 3. 终止面必须统一到一个 id

三套身份互不通用，这是本决策最大的工程障碍：

| 层 | 身份 | 现有能力 |
|---|---|---|
| `ISystemActuatorRegistry` | `taskId`（如 `local_bash_*`） | `CancelTaskAsync` / `CancelTasksForAgentAsync` / 强制全杀 |
| `SessionToolMap` | `InstanceId`（`bash:<cmd>#<pid>`） | `TryKillProcess`（按 pid tree-kill） |
| `IAgentService` | `agentId` | `StopAgentAsync` / `InterruptSubAgentAsync` |

主代理要能"结束"，就必须拿到**可在同一入口兑换的 id**。方案：注册工具时把
`BackgroundTaskId`（若已知）与 `InstanceId` 一起写进 `ToolLifecycleInfo`，到期提示同时给出两者；
新增工具 `background_task_control`（`action=list|stop`，按 `task_id` 或 `instance_id` 解析）。

### 4. 兜底：只有"最终硬上限"，没有"到期即杀"

- `DecisionThreshold` 到点：提示（可多次，间隔递增）。
- `HardLimitThreshold`（建议 30min，可配）：**先二次确认，再兜底终止**——
  越过硬上限只投递一次 `<tool-hard-limit>`（带 `shell_background_extend` 活路 + `shell_background_cancel`），
  `GracePeriod`（建议 2min）内无人决策才强制终止，并投递 `<background-hard-killed>`。
  理由：编译类命令超过一次上限是常态，直接杀等于让主代理从头重跑全部工作。
- 无主代理可投递（`NoTarget`）时：按 `HardLimitThreshold` 处理，不额外提前杀。

## 分阶段实施

| 阶段 | 内容 | 前置 | 验收 | 状态 |
|---|---|---|---|---|
| P0 | `ToolLifecycleInfo` 增 `BackgroundTaskId`；注册时带上 | 无 | 单测：到期事件同时给出 instance 与 task_id | ✅ |
| P1 | 把后台句柄送到主代理手里（**复用既有 `shell_background_cancel/list`，不新造工具**） | P0 | `<tool-expired>` 直接输出可粘贴的 `shell_background_cancel task_id="…"` | ✅ |
| P2 | 到期改为提示，停止自动杀；加硬上限兜底（硬上限同样先问、宽限后才杀，且可续期） | P1 | `SessionToolMap` 单测：到期只返回待决、不杀；硬上限先提醒一次、宽限后才杀；续期可撤回终止 | ✅（`HardLimit` 30 分钟 / `GracePeriod` 2 分钟，均可配） |
| P3 | 用户手动关闭 → 终止 + 投递 `<background-cancelled>` | P1、P2 | 单测 + GUI 手动验收：点关闭后主代理收到事件并改口 | ✅（引擎泵 + GUI 两通道） |
| P4 | 子代理启动默认后台 + 有界同步等待（60s） | P2 | 单测：未指定即后台；预算内完成回结果；超时只回句柄；默认后台不收窄工具域 | ✅（`AgentBackgroundSpawnMiddleware`） |
| P5 | 工具调用默认后台化（返回句柄） | P1–P4 | 全链路回归 | ⬜ |

## 考虑过的替代方案

| 方案 | 放弃原因 |
|---|---|
| 只把到期杀人改成到期提示 | 主代理没有终止手段，提示等于把死结交给它（P1 必须先落地） |
| 在前台直接 Kill，不发事件 | 主代理会继续等一个已死的任务，产生悬空等待；且违反"前台只展示" |
| 保留自动杀，只加一条提示 | 与用户口径冲突：决策权应在主代理，而不是执行层抢先 |
| 用 `SessionToolMap` 的 instance 作为唯一 id | registry 的 `CancelTaskAsync` 不认它；两套进程管理（registry 与 pid 跟踪）必须显式桥接 |
| 一次性把所有工具后台化 | 工具结果契约（同步返回值）改动面过大，必须先有 `background_task_control` 与句柄投影 |

## 阶段 A 已实现（2026-11-30）

| 改动 | 位置 | 效果 |
|---|---|---|
| 到期交权 | `SystemActuatorCommandContext.Background/Detach` | 转后台时前台 `ResultTask` 立刻以"已后台化"完成（`BackgroundTaskId` + `AssistantAutoBackgrounded`/`BackgroundedByUser`），进程继续跑；真实退出走新增 `ExitTask` |
| 取消到期处决 | `AbsoluteTimeoutMiddleware` | 到上限不再 `Cancel + KillByCommand`，改为 `TryDetach`（转后台交句柄）；只有拿不到执行上下文时才回退旧的"中断 + 杀 + 超时结果" |
| 取消阈值处决 | `SessionToolMap.StartMonitoring` | `KillThreshold` 到点只投递一次事件（`KillNotifiedAt` 去重），杀进程只在越过 `HardLimit`（默认 30 分钟）仍无人决策时兜底 |
| 句柄一致性 | `Background/Interrupt/CompactAsync/ForegroundTaskRegistry.BackgroundAll` | 后台任务 ID 统一复用命令自身 `TaskId`，否则 registry 按 `TaskId` 建索引查不到句柄 |
| 不误杀后台进程 | `ShellExecutionMiddleware` | 转后台的命令不再走 `await using` 释放（`DisposeAsync` 会杀进程），所有权移交 registry |
| 完成唤醒 | `SystemActuatorRegistry` + `IAgentWaker` | 后台任务真实结束时按会话唤醒：空闲开会话轮，运行中入 steer/邮箱，不再"跑完了没人知道" |
| 终止面（不新造工具） | `SessionToolMap.TrySetBackgroundTaskId` + `ToolLifecycleInfo.BackgroundTaskId` | 转后台时把句柄回填进生命周期条目，`<tool-expired>` 直接给出 `shell_background_cancel task_id="local_bash_…"` —— 终止能力本来就由 `shell_background_cancel` 提供，缺的是句柄没送到主代理手里 |
| 提示语修正 | `ToolTimeoutNotifier` | `tool-killed` → `tool-expired`，明确"仍在运行"，避免主代理误判后重跑 |

**验收**：`Hands.Shell.Tests` 566 全绿（含新增 `ShellExecutionMiddlewareTests` 2 条：后台化不得 Dispose、前台完成必须 Dispose）；
`Hands.ToolHandlers.Tests` `SessionToolMap` 26 全绿（含新增"到期事件只投递一次且进程仍在 map"）；
`Composition.Tests` `ToolTimeoutNotifier/AgentWaker` 12 全绿（含"提示语必须含 `tool-expired` 与 `仍在运行`"）。

## 阶段 B 已实现：用户关闭回灌 + 时长记忆（2026-11-30）

| 改动 | 位置 | 效果 |
|---|---|---|
| 事件原因 | `WakeReason.BackgroundTaskCancelled` | 取消与完成分开归因，主代理不会把"被用户关掉"误读成"跑完了" |
| 共用文案 | `BackgroundEventTexts.UserCancelled(kind, taskId)` | 引擎泵与 GUI 会话说同一句话，避免两条通道两套措辞 |
| 引擎通道 | `BackgroundTaskEventPump.StopTaskAsync → NotifyUserCancelledAsync` | 停止成功后按会话状态投递：空闲 `StartedTurn` 直接开轮；运行中/无目标走邮箱；冷却期丢弃；无 `sessionId` 整体跳过 |
| GUI 通道 | `IJccChatSession.NotifyBackgroundTaskCancelledAsync`（默认成员）+ `JccChatSession` 实现 | 取 `IAgentWaker` + `ISteerInputMailbox`，按 `WakeOutcome` 决定开轮或邮箱兜底 |
| GUI 接线 | `DshJobService.KillAsync` | **引擎确认停止之后**才回灌；停止被拒则不发事件（不谎报），回灌失败不影响停止受理 |
| 时长记忆 | `IToolDurationHistory` + `ToolDurationHistory` + `ShellToolHandlers` | 命令耗时落盘（`%LOCALAPPDATA%\JoinCode\tool-durations.json`，特征键=目录末段+工具与前一个子命令）；未显式给 `timeout` 时按 P75×1.25 抬升默认值（上限 25 分钟），**上下文压缩后仍生效**，不再"上次 4 分钟、这次又从 3 分钟被杀" |
| 到期提示带出历史 | `ToolLifecycleInfo.CommandSignature` → `ToolTimeoutInfo.CommandSignature` → `ToolTimeoutNotifier` | `<tool-expired>` 直接输出"同类命令中位 4m0s；下次请显式给 timeout_ms≥N"，模型不用凭记忆估时长 |
| 退出收尾 | `SessionToolMapMonitoringHostedService.StopAsync → KillAll` | CLI 退出时清掉仍在跑的工具子进程；否则前台已经没了，进程还在系统里没人能停 |
| list 视图合并 | `ShellToolHandlers.ShellBackgroundListAsync` + `FormatRunningProcessesSection` | `shell_background_list` 追加"仍在运行的进程"小节（PID/命令/已运行/后台句柄）：registry 只认已转后台的任务，未转后台但仍在跑的命令此前在主代理视野里是隐形的 |
| 观测计数 | `BackgroundEventMetrics`（Interlocked）+ 5 个打点 | `expired_prompted / decided_continue / decided_stop / user_cancelled / hard_killed` 五项计数；`shell_background_list` 末尾直接输出快照，用于验收"决策权是否真的交回"；0173 P5c 追加 `tool_offloaded / tool_completed` 两项 |

**验收**：`Host.Tests`（`BackgroundTaskEventPump|BridgeServeLoop`）47 全绿（含"空闲会话开轮""轮内邮箱兜底""无会话静默跳过"）；
`NativeGui.Core.Tests`（`DshJobService`）6 全绿（含"kill 成功后必须回灌""停止被拒不回灌"）；
`Hands.Shell.Tests` 573 全绿（含新增 7 条时长记忆：特征键 / 抬升 / 钳制 / 噪声过滤 / 落盘往返）；
`NativeGui.Host` / `NativeGui.Core.Tests` / `JoinCode`（cli）均 0 警告 0 错误。

## 阶段 C 已实现：续期手段 + 硬上限二次确认（2026-12-01）

| 改动 | 位置 | 效果 |
|---|---|---|
| 硬上限二段确认 | `SessionToolMap.ToolLifecycleInfo.HardDeadline/HardWarnedAt` + `CheckHardLimits` | 越过硬上限只记 `HardWarnedAt` 并返回待提醒，不再当场 `TryKillProcess`；`GracePeriod` 过后才返回待终止 |
| 续期 | `SessionToolMap.TryExtend(taskId / pid, extension)` | 按 `BackgroundTaskId` 或 `pid` 后移截止时刻；同时清 `HardWarnedAt`，使下一轮再问一次而不是沿用旧判定 |
| 二次确认提示 | `IToolTimeoutNotifier.NotifyHardLimitAsync` + `WakeReason.ToolHardLimit` + `BuildHardLimitPrompt` | 独立唤醒原因，避免与到期事件同 reason 被冷却去重吃掉；文案给出两条活路与"什么都不做则宽限后终止" |
| 续期工具 | `ShellToolHandlers.ShellBackgroundExtendAsync` + `ShellToolName.ShellBackgroundExtend`（`shell_background_extend`） | 按 `task_id` 或 `pid` 续期，默认 10 分钟；未命中时提示先用 `shell_background_list` 对齐句柄 |
| 前台命令也可续期 | 同上（`pid` 分支） | 还没转后台的命令没有 `task_id`，只能按 `pid` 续期——否则"到期提示"对这批命令依旧是死结 |

**验收**：`Hands.ToolHandlers.Tests` 644 全绿（含新增 5 条：首次越限只提醒不杀 / 同条只提醒一次 / 宽限后返回终止 /
续期后移截止且抑制提醒 / 续期清标记后可再确认 / 未知目标返回 false）；
`Composition.Tests` 1214 全绿（含新增 2 条：硬上限提示必须含 `tool-hard-limit` 与 `shell_background_extend task_id`、
前台命令按 `pid=` 给出续期）；
`Hands.Shell.Tests` 576 / `NativeGui.Core.Tests` 426 / `NativeGui.Host.Tests` 50 全绿；
`JoinCode`（cli）/ `NativeGui.Host` 均 0 警告 0 错误。

## 阶段 D 已实现：GUI 逐会话收尾（2026-12-01）

| 改动 | 位置 | 效果 |
|---|---|---|
| 会话级收尾入口 | `IJccChatSession.StopSessionBackgroundWorkAsync`（默认空实现）+ `JccChatSession` 实现 | 停本会话监控循环并 `KillAll` 本会话仍在跑的工具子进程；未注册 `SessionToolMap` 的占位装配直接返回，不炸 |
| 关闭即收尾 | `JccChatSession.DisposeAsync` | 先收尾后台工具进程再释放引擎 Host：GUI 关窗口/切会话走的是 DisposeAsync，托管服务不会被停 |
| 释放路径兜底 | `SessionToolMapMonitoringHostedService` 增 `IDisposable` + `Interlocked` 幂等 | CLI 先 `StopAsync` 再由容器释放时第二次是无操作；即便会话侧没调，容器释放也会收尾 |

**验收**：`NativeGui.Host.Tests` 53 全绿（含新增 3 条：`DisposeAsync` 必须清工具条目 / 收尾入口幂等 / 无 `SessionToolMap` 不抛）；
`Composition.Tests` 1215 全绿（含新增"`Dispose` 也收尾且幂等"）；`NativeGui.Core.Tests` 426 全绿；`JoinCode`（cli）/ `NativeGui.Host` 均 0 警告 0 错误。

## 阶段 E 已实现：子代理到期交权（2026-12-01）

| 改动 | 位置 | 效果 |
|---|---|---|
| 到期探测 | `AgentServiceImpl.ScheduleSubAgentExpiryProbe`（后台 spawn / resume 两处接线） | 后台子代理启动即挂一次探测；到点后先确认"仍在运行"再提示，已结束的静默跳过（完成事件那条通道负责通知） |
| 只提示不终止 | `AgentServiceImpl.SubAgentExpiryThreshold`（默认 15 分钟，非正值退回默认） | 越过阈值**不**调用任何停止接口，只把"仍在运行"这个事实交回主代理 |
| 独立事件原因 | `WakeReason.SubAgentExpired` | 与工具到期/子代理完成分开归因，避免被同类冷却窗口吃掉 |
| 共用文案 | `BackgroundEventTexts.SubAgentExpired(agentId, description, elapsed)` | 明写"仍在运行"，并给出 `subagent_control action="pause|stop" id="…"` 两条活路 |
| 去重 | `_expiryNotified`（完成时移除） | 同一子代理只打扰主代理一次 |
| 观测 | `BackgroundEventMetrics.SubAgentExpired` 计数 | `shell_background_list` 末尾的 `Background events:` 行多一项 `subagent_expired=` |

**验收**：`Agents.Tests` 650 全绿（含新增 4 条：文案必须写"仍在运行"并带 pause/stop 命令 / 投递带 `SubAgentExpired` 原因落到目标会话 /
无唤醒器返回 false 不抛 / 非正阈值退回默认）；
`JoinCode`（cli）与 `NativeGui.Host` 均 0 警告 0 错误。

## 阶段 F 已实现：子代理默认后台 + 60 秒有界等待（2026-12-01）

先纠正一个事实：**fork 工具路径本来就是后台的**（`AgentForkMiddleware` 显式 `RunInBackground = true`，
`ForkExecutionMiddleware` 只打标记、由 Manager 起后台任务，不存在二次执行）。真正会整轮阻塞的是
`agent` 工具——`RunInBackground` 默认 `false`，主代理会同步等子代理整个生命周期。

| 改动 | 位置 | 效果 |
|---|---|---|
| 默认后台 | `AgentCreateOptions.RunInBackground = null` + `AgentBackgroundSpawnMiddleware`（`?? true`） | 不表态 = 后台启动；只有调用方明确"下一步要用结果"才走前台流式 |
| 有界同步等待 | `AgentBackgroundSpawnMiddleware.SyncWaitBudget`（默认 60s）+ `TryAwaitCompletionAsync` | 预算内跑完照旧把结果返回给主代理（短任务体验不变）；超时立刻交还 `agentId`，由完成事件唤醒 |
| 不取消代理 | 同上（`Task.WhenAny` + 独立延时，等待用 `CancellationToken.None`） | 预算用尽只是"这一轮不再等"，后台子代理继续跑，完成通知仍然有效 |
| 工具域不被顺手收窄 | 同上（`context.RunInBackground is true` 才用 `AllowedTools` 白名单） | 默认后台只拒绝交互工具（`DeniedTools`）+ 固定 Unattended；否则 git 等父代理工具会凭空消失且不报错 |

**验收**：`Hands.ToolHandlers.Tests` 650 全绿（含新增 6 条：未指定即后台 / 预算内回结果 / 超时只回句柄且不阻塞 /
显式前台不 spawn / 默认后台不收窄工具域 / 显式后台仍用严格白名单）；`JoinCode` 与 `NativeGui.Host` 0 警告 0 错误。

**已知取舍**：默认后台后，GUI 不再内联流式展示子代理过程（改由后台面板 + 完成事件展示），这是"前台只展示、执行在后台"的直接代价。

## 仍然未做

- **`background_task_control` 是否新增**：`list` 已经能在 `shell_background_list` 里看全（registry 任务 + 进程面），但"停止"仍需模型知道两个 id 语义（`task_id` 与 `agentId`）；要不要一个统一工具待定。
- **GUI 会话收尾**：已实现（阶段 D）——`JccChatSession.DisposeAsync → StopSessionBackgroundWorkAsync` 逐会话终止工具子进程，容器释放路径再兜一层。
- **待拍板的数值**：`HardLimit` 30 分钟、`GracePeriod` 2 分钟、同步 fork 显式等待上界（建议 180s）——目前都是可配默认值，未经用户确认。

## 后果

- 正面：到期决策回到主代理；用户操作与主代理认知对齐；工具与子代理的等待都有上界且可被显式收尾。
- 负面：多一层待决状态（需要"下个决策点"计时器）；必须引入硬上限兜底，否则进程泄漏。
- 观测：计数已实现（`BackgroundEventMetrics`，0173 P5c 起共八项），通过 `shell_background_list` 末尾的
  `Background events: expired=… waited=… stopped=… cancelled=… hard_killed=… subagent_expired=… tool_offloaded=… tool_completed=…` 读取；
  若 `hard_killed` 长期为 0 且 `waited/stopped` 有增长，说明"决策权交回"真的生效。
- 未解决：`KillAll` 仍无生产调用（会话收尾缺失）；TUI 跨进程唤醒（ADR 0171 §2 已标注）。

## 与 ADR 0171 的分工

0171 解决"事件怎么送到宿主"（投递通道，已实现）。
0172 解决"事件到了之后谁有权决定"（所有权，本文）。两者都需要 0171 的 `IAgentWaker`，0172 的 P2 直接复用它。

