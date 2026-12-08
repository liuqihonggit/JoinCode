# TASK163 睡眠唤醒：活跃时长预算、决策送达与前台可停
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 状态：**已完成**（P0–P3 主路径已落地；2026-12-03 补齐六条需求复查的三处缺口：未送达兜底 / GUI 睡眠旁白 / 面板三类任务覆盖；同日补齐 TUI 面板耗时；仅剩真机睡眠验收与三个数值待观测，见 ADR 0177 §9.5）
> 决策依据: [ADR 0177](../../implemented/adr/architecture/0177-sleep-resume-active-runtime.md)
> 上游: [DSG054 §9「万物皆后台」](../design/DSG054-主会话后台化Ctrl+B设计.md)
> 关联: [ADR 0171](../adr/architecture/0171-background-event-wakeup-to-host.md)、[ADR 0172](../../implemented/adr/architecture/0172-execution-ownership-background.md)、[ADR 0173](../../implemented/adr/component_strategy/0173-tool-execution-semantics-registry.md)

## 1. 用户诉求与结论

| # | 用户诉求 | 结论 | 落点 |
|---|---|---|---|
| 1 | 睡眠数小时后唤醒，会不会直接掐死工具？要有"运行时长的保护" | **不会**：判定改活跃口径，睡眠不消费预算；只有硬上限提醒已送达且活跃宽限期过完才兜底终止 | P0：`ActiveRuntimeClock` + `SessionToolMap` 判定改活跃；P0.5：三处定时器改分片等待 |
| 2 | 有没有时间倒退屏蔽？ | **没有**。判定面全是 `DateTime.UtcNow`；墙钟回拨会无限延长预算 | P0：墙钟只做显示；回拨计数，判定只用单调钟 + 调度缺口 |
| 3 | 应该让 harness 提示发起任务的 AI 代理，由它决定是否掐死 | 方向已由 ADR 0172 落地，但缺"送达回执"；TUI 根本没有唤醒目标 | P1：`DecisionDeliveredAt` + 未送达不处决；P2：TUI 注册 `IAgentWakeTarget` |
| 4 | 为了避免卡死有哪些工作？ | 已有交权/句柄/去重/EOF 感知；缺恢复对账、分片等待、有界等待、双口径展示 | P0–P3，见 §3 |
| 5 | 用户可能误会，应主动告知"AI 已感知" | **没有**任何用户可见提示；通知只进模型上下文 | P3：`system_notice` + 工具任务双口径（面板只显示运行中状态） |
| 6 | 保证用户可以通过前台交互掐死后台任务 | TUI 面板看不到也停不了 Shell 任务；`/tasks kill` 能停但不回灌 AI；停止失败会谎报 cancelled | P2：Shell 进面板 + `x` 停止 + `/tasks kill` 回灌 |

## 2. 现状取证（file:line）

| 事实 | 证据 |
|---|---|
| 判定用墙钟 | `SessionToolMap.cs:69-75`（`now - StartTime`）、`:321-322`（`EffectiveHardDeadline`）、`:385`（`now - HardWarnedAt`） |
| 后台任务期间允许睡眠 | `SystemActuatorBase.cs:244-256`（`DetachTo(context.ResultTask)`）；`SystemActuatorCommandContext.cs:232-241`（转后台即完成 `ResultTask`） |
| 唤醒后首 tick 可杀 | `SessionToolMap.cs:230-304`（`CheckTimeouts` 先写 `KillNotifiedAt`，`CheckHardLimits` 同 tick 判定；`GracePeriod=2min`） |
| 三处定时器在唤醒时到期 | `AbsoluteTimeoutMiddleware.cs:63-75`、`SystemActuatorCommandContext.cs:85-91`、`AgentServiceImpl.cs:796` |
| 历史时长只抬默认 timeout | `ToolDurationHistory.cs:71-89`、`ShellToolHandlers.cs:87-93`；无样本退 `DefaultTimeoutMs=180_000`（`:10`） |
| 展示用墙钟 | `ShellToolHandlers.cs:264-281`、`ToolTaskHost.cs:198-211` |
| TUI 无唤醒目标 | ADR 0171 `:121` 标 ❌；全仓只有 GUI 的 `DshAgentWakeTarget` |
| TUI 面板停不了 Shell | `BackgroundTaskEventPump.cs:114-138`（只处理 fork/teammate）；`EngineTurnClient.cs:127` |
| `/tasks kill` 不回灌 | `TasksCommand.cs:104-110` → `CancelTaskAsync`，无 `NotifyBackgroundTaskCancelledAsync` |
| 停止失败会谎报 | `BackgroundTaskEventPump.StopTaskAsync` catch 里置 `dispatched = true`（`:124-131`），照样发 `cancelled` 并告诉 AI"用户已取消" |
| 显式停止重复计数 | `SystemActuatorRegistry.cs:207-208` + `SessionToolMap.cs:177`，同一次停止记两次 `DecidedStop` |

## 3. 分批施工

### P0 活跃时长口径（已完成）

- 新增 `IActiveRuntimeClock` / `ActiveRuntimeClock`（`Abstractions.Primitives.Clock`）。
- `ToolLifecycleInfo`：`ShouldWarn/ShouldKill/IsTimedOut` 改活跃参数；`HardDeadline` → `HardLimitExtension`；`HardWarnedAt` → `HardWarnedActiveMs`；新增 `ActiveAnchorMs`。
- `SessionToolMap`：注入活跃时钟（`Clock` 只读属性）；`Register` 记锚点；`CheckTimeouts()`/`CheckHardLimits()` 无 `now`；`TryExtend` 加活跃上限；监控 tick 先 `Advance`；`ToTimeoutInfo` 用活跃时长并算 `Suspended`。
- `ToolTimeoutInfo`：`Elapsed` 改活跃；新增 `Suspended`；`ToolTimeoutNotifier` 的 `<tool-expired>` / `<tool-hard-limit>` 插入"其中系统睡眠/挂起 X 未计入活跃时长"行。
- 展示：`FormatRunningProcessesSection` 用 `ActiveElapsed` 双口径（活跃 Xs（挂起 Ys））。

**验收**：`Hands.ToolHandlers.Tests` + `Hands.Shell.Tests` 全绿；新增四类时钟单测与"墙钟跳 3h / 活跃 0 不产生到期"用例。

### P0.5 定时器改分片等待（已完成）

- `AbsoluteTimeoutMiddleware`：`Task.Delay(absoluteTimeout)` 改为 `WaitForActiveBudgetAsync` 分片（30s/片，片间用 `ActiveRuntimeClock` 只累计被调度时长；`ct` 取消时交回 `await exec`，不抢先交权）。
- `SystemActuatorCommandContext` 超时 timer：唤醒回调先算 `RemainingTimeoutBudget()`（活跃口径），剩余 > 0 时按剩余活跃时长重排 `Timer.Change`，不立刻转后台。
- `SystemActuatorBase` 两处 `StartAsync` 注入 `clock: ToolMap?.Clock`。
- `AgentServiceImpl.ProbeSubAgentExpiryAsync`：`Task.Delay(threshold)` 改为 `WaitActiveAsync` 分片，睡眠不推进子代理到期提示。

### P1 决策义务（已完成）

- `IToolTimeoutNotifier` 三个方法改返回 `ToolNoticeReceipt`（`Delivered` / `Undeliverable`）；`ToolTimeoutNotifier.DeliverAsync` 映射：`StartedTurn`/`RunningNoop` → Delivered；`Throttled`/`NoTarget`/`Rejected`/无 waker → Undeliverable。
- `ToolLifecycleInfo` 增 `DecisionDelivered` / `DecisionDeliveredAt`。
- `CheckHardLimits`：未送达不处决；按活跃宽限期重试投递（每过一个宽限期重投一次，不每 tick 刷屏）；`TryExtend` 同时清 `DecisionDelivered`。
- `SessionToolMap.MarkHardLimitDelivery` 回填回执；监控循环投递后立刻回填。

### P2 前台可停（已完成，GUI 余项见 §9）

- `BackgroundTaskEventPump` 增 `shell` kind：快照把 `ISystemActuatorRegistry` 里 `Running` 的后台 shell 任务推进面板；`StopTaskAsync("shell", id)` 调 `CancelTaskAsync`，只有返回 true 才发 `cancelled` 并回灌主代理。
- 修停止失败谎报：catch 不再置 `dispatched = true`，失败保留 running、不回灌假"用户已取消"。
- 修 `DecidedStop` 双计：`SystemActuatorRegistry.CancelTaskAsync` 去掉重复的 `RecordDecidedStop()`（`MarkExplicitStop` 已记一次）。
- TUI `EngineSession` / CLI `BridgeServeCommand` 把 `ISystemActuatorRegistry` 注入泵，Shell 任务进入同一后台任务面板，`x` 可直接掐死。
- TUI 注册 `IAgentWakeTarget`：新增 `TuiAgentWakeTarget`，`EngineSession` 在构造 client 后注册、每轮开始按当前会话 ID 重新登记（应对 `/clear` 换代）；空闲时后台事件可直接开一轮叫醒主代理。
- `/tasks kill` 停止 Shell 任务成功后，经 `IAgentWakeTarget` / `ISteerInputMailbox` 回灌"用户已取消"，主代理不再继续等一个已被杀掉的进程。
- GUI `DshJobService` 接 Shell（2026-12-03 补齐）：门面增加 `GetBackgroundShellTasksAsync` / `StopBackgroundShellTaskAsync`
  接 `SessionToolMap`，三类任务进同一张表；`shell` 用 `kind=bash`（前端已知取值），
  停止按会话归属校验，跨会话拒绝。`SessionToolMap.TryStop` 负责按实例键杀进程树并记 `user_cancelled`。

### P3 用户感知与观测（主路径完成）

- `IActiveRuntimeClock.SuspendedDetected` 事件：监控 tick 检测到缺口时触发；TUI `EngineSession` 订阅后经泵 `PublishSystemNotice` 上屏"检测到系统睡眠/挂起 X：已从后台任务活跃计时中剔除，正在运行的任务不会因睡眠被判超时"。
- `BackgroundEventMetrics` 增 `suspend_gaps` / `expired_suppressed_by_suspend`：缺口次数 + 旧墙钟口径本会误报、被活跃口径挡下的任务数。
- `ToolTaskHost.ToSnapshot` 改活跃口径：快照 `Elapsed` 只算活跃，新增 `Suspended`；`tool_task_list` / `tool_task_output` / `tool_task_cancel` 展示"活跃 X（其中系统睡眠/挂起 Y 未计入）"。
- 面板耗时（2026-12-03 补齐）：`IEventConsumer.OnBackgroundTask` 增 `detail`，shell 走 `SessionToolMap` 活跃口径、
  托管工具走快照 `Elapsed/Suspended`，fork/teammate 无来源就不写；TUI 面板行尾追加
  `· 已运行 3m12s（其中睡眠/挂起 2h0m 未计入）`（只对运行中条目）；措辞与 5s 门槛收在
  `BackgroundEventTexts.TaskRuntime`，GUI 面板 Detail 委托同一实现。
- 未做：`killed_without_decision`（当前送达门控下恒为 0，暂不单列）。
- 前端不渲染 `session/notice`：DSH 0.2.0-rc.2 的事件 `type` 是开放字符串且带 `ignorable`，未知类型不打断流、
  只是没有渲染器 —— 不是缺陷，前端升级后宿主侧无需改动（ADR 0177 §9.4）。

## 4. 文件树

```
docs/proposed/
├── adr/0177-sleep-resume-active-runtime.md                    [新增] 决策
└── task/TASK163-sleep-resume-active-runtime.md                [新增] 本文件

modules/abstractions/abstractions_primitives_clock/src/
└── ActiveRuntimeClock.cs                                      [新增] 活跃时钟 + 墙钟回拨/挂起判据 + SuspendedDetected

modules/cognition/hands_shell/system_actuator/abstractions/
├── SessionToolMap.cs                                          [修改] 判定改活跃口径、锚点、续期、送达门控
├── SystemActuatorCommandContext.cs                            [修改] 超时 timer 按活跃剩余重排
├── SystemActuatorBase.cs                                      [修改] 注入 ToolMap.Clock
└── SystemActuatorRegistry.cs                                  [修改] 去掉 DecidedStop 重复计数

modules/cognition/hands_shell/shell/handlers/
├── middleware/AbsoluteTimeoutMiddleware.cs                    [修改] WaitForActiveBudgetAsync 分片
└── tool_handlers/ShellToolHandlers.cs                         [修改] 展示双口径

modules/abstractions/abstractions_primitives_interfaces/src/
├── process/IToolTimeoutNotifier.cs                             [修改] Elapsed 活跃 + Suspended + ToolNoticeReceipt
└── process/BackgroundEventMetrics.cs                            [修改] suspend_gaps / expired_suppressed_by_suspend

modules/composition/composition/dependency_injection/core/
└── ToolTimeoutNotifier.cs                                      [修改] 回执映射、挂起/无样本文案

modules/llm/agents_coordinator_core/AgentServiceImpl.cs          [修改] 子代理探测按活跃计时

modules/apps/engine/adapters/BackgroundTaskEventPump.cs          [修改] shell kind、快照、停止、SystemNotice
modules/apps/native_tui_host/EngineSession.cs                    [修改] 注入 registry + 订阅睡眠旁白
modules/apps/native_tui_host/TuiAgentWakeTarget.cs               [新增] TUI 唤醒目标（空闲开轮叫醒主代理）
modules/apps/cli/core/commands/core/BridgeServeCommand.cs        [修改] 泵注入 registry
modules/cognition/hands_core/tool_handlers/core/task_host/ToolTaskHost.cs [修改] 活跃口径 + 挂起时长
modules/cognition/hands_core/tool_handlers/system_tools/task_host/ToolTaskToolHandlers.cs [修改] 双口径展示
modules/composition/slash/brain/task/TasksCommand.cs             [修改] /tasks kill 停止后回灌主代理
modules/composition/composition/dependency_injection/infrastructure/ServiceRegistration.Bridge.cs [修改] 注册 IActiveRuntimeClock 单例

test/unit/host.tests/bridge/BackgroundTaskEventPumpTests.cs     [修改] 停止不谎报 + shell 停止/快照用例
modules/cognition/hands_tool_handlers_tests/core/ToolTaskHostTests.cs [修改] 活跃 11s / 挂起 3h 快照用例
modules/cognition/hands_tool_handlers_tests/session_tool_map/    [修改] 假时钟、硬上限送达门控、指标
```

## 5. 验收表（四列，强制）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ActiveRuntimeClock`（活跃累计、双判据挂起、回拨计数） | `SessionToolMap` 监控 tick、`CheckTimeouts/CheckHardLimits` | ✅ | ✅ 单测 5 场景绿；真机睡眠 ❌（需用户合盖） |
| `ToolLifecycleInfo` 活跃锚点/活跃上限/活跃宽限/送达回执 | 注册（`SystemActuatorCommandContext`）、续期（`shell_background_extend`）、硬上限门控 | ✅ | ✅ 48→51 项 map/时钟/指标单测绿；真机 ❌ |
| `ToolTimeoutInfo.Elapsed` 活跃口径 + `Suspended` | `ToolTimeoutNotifier` 三类提示语 | ✅ | ✅ 提示语单测/编译绿；真机 ❌ |
| 睡眠恢复对账（注销死进程） | `SessionToolMap.ReapDeadProcesses` | ✅ | ✅ 编译 0 错误；真机睡眠 ❌ |
| 双口径展示 | `shell_background_list` 进程面 / `tool_task_list` 工具任务面 | ✅ | ✅ `RunningProcess` + `ToolTaskHost` 单测绿；TUI 面板不显示耗时字段（只显示运行中状态） |
| 三处定时器按活跃重排 | `AbsoluteTimeoutMiddleware` / 命令 timer / 子代理探测 | ✅ | ✅ `AbsoluteTimeoutMiddleware` 1s 用例绿；真机睡眠 ❌ |
| 送达回执 + 未送达不处决 | `CheckHardLimits` / `MarkHardLimitDelivery` | ✅ | ✅ "未送达不杀、宽限后重投"用例绿；真机 ❌ |
| `shell` 任务进面板 + 前台掐死 | `BackgroundTaskEventPump` / TUI `x` / CLI bridge | ✅ | ✅ 26 项 pump 用例绿；TUI 真机点击 ❌ |
| TUI 注册 `IAgentWakeTarget` | `TuiAgentWakeTarget` / `EngineSession.EnsureWakeTarget` | ✅ | ✅ `NativeTui.Host` 编译 0 警告 0 错误；真机唤醒 ❌ |
| `/tasks kill` 停止后回灌主代理 | `TasksCommand.NotifyUserCancelledAsync` | ✅ | ✅ `Slash` 编译 0 警告 0 错误；真机 ❌ |
| `ToolTaskHost` 活跃 / 挂起双口径 | `ToolTaskHost.ToSnapshot` / `ToolTaskToolHandlers` | ✅ | ✅ 8 项 `ToolTaskHostTests` 绿（活跃 11s + 挂起 3h，终态后不再增长） |
| 停止失败不谎报 + `DecidedStop` 单计 | `StopTaskAsync` / `CancelTaskAsync` | ✅ | ✅ "引擎抛异常不发 cancelled"用例绿；真机 ❌ |
| 睡眠恢复旁白 | `IActiveRuntimeClock.SuspendedDetected` → TUI `SystemNotice` | ✅ | ✅ 编译绿 + 时钟事件单测；TUI 真机上屏 ❌ |
| `suspend_gaps` / `expired_suppressed_by_suspend` 指标 | `BackgroundEventMetrics.FormatLine` | ✅ | ✅ 指标格式/计数单测绿 |

## 6. 验证方案

**确定性单测（P0）**

1. 单调钟停走 + 墙钟跳 3h → `Active` 只加 5s，`Suspended` 加 3h。
2. 单调钟与墙钟同跳 3h → 判为挂起（调度间隔异常），`Active` 不增。
3. 墙钟回拨 1h → `WallRollbacks=1`，`Active` 仍按单调钟推进。
4. 正常 5s tick × 6 → `Active=30s`。
5. `SessionToolMap`：注册后墙钟跳 3h、活跃 0 → `CheckTimeouts/CheckHardLimits` 空；再推进活跃 6min → 只出一次 `<tool-expired>`，进程仍在。

**真机验收（需要用户配合，无法在 CI 造睡眠）**

- 启动 `jcc.exe` 跑一条 3 分钟以上的命令 → 合盖睡眠 ≥30 分钟 → 唤醒，观察：无 `<tool-expired>`、无进程被杀、`shell_background_list` 显示"活跃 Xm（挂起 Ym）"。
- 记录真实命令输出到本任务文档末尾。

## 7. 本任务不做

- 不为后台任务长期阻止睡眠（合盖拦不住，耗电与用户预期都不对）。
- 不改 TUI 为并发查询（沿用 ADR 0171 边界：唤醒 = 新查询）。
- 不把 P2/P3 混进 P0 提交，按批次独立编译与验收。

## 8. 实现与验证记录（真实命令输出）

| 批次 | 编译/测试命令 | 结果 |
|---|---|---|
| P0 | `dotnet build .../Hands.Shell.csproj -c Debug --no-restore` | 0 警告 0 错误 |
| P0 | `dotnet test Hands.ToolHandlers.Tests --filter "SessionToolMap\|ActiveRuntimeClock\|BackgroundEventMetrics"` | **48 passed / 0 failed** |
| P0 | `dotnet test Hands.Shell.Tests --filter "RunningProcess\|AbsoluteTimeout"` | **11 passed / 0 failed** |
| P0 | `dotnet test Composition.Tests --filter "SessionToolMapMonitoringHostedService\|ToolTimeout"` | **12 passed / 0 failed** |
| P0.5 | `dotnet build .../Hands.Shell.csproj` | 0 警告 0 错误 |
| P0.5 | `dotnet test Hands.Shell.Tests --filter "AbsoluteTimeoutMiddleware\|RunningProcess"` | **10 passed / 0 failed** |
| P1 | `dotnet build .../Composition.csproj` | 0 警告 0 错误 |
| P1 | `dotnet test Hands.ToolHandlers.Tests --filter "SessionToolMap\|..."` | **51 passed / 0 failed**（含"未送达不杀 + 宽限后重投"） |
| P2 | `dotnet build .../JoinCode.Engine.csproj` / `NativeTui.Host.csproj` / `JoinCode.csproj` | 均 0 警告 0 错误 |
| P2 | `dotnet test Host.Tests --filter "BackgroundTaskEventPump"` | **26 passed / 0 failed**（含 shell 停止/快照、停止失败不谎报） |
| P2 | `dotnet build .../Slash.csproj`（`/tasks kill` 回灌） | 0 警告 0 错误 |
| P3 | `dotnet build Hands.Core.csproj` / `Composition.csproj` / `Slash.csproj` / `NativeTui.Host.csproj` / `JoinCode.csproj` | 均 0 警告 0 错误 |
| P3 | `dotnet test Hands.ToolHandlers.Tests --filter "ToolTaskHostTests\|SessionToolMap\|ActiveRuntimeClock\|BackgroundEventMetrics\|ToolTaskToolHandlers"` | **67 passed / 0 failed** |
| P3 | `dotnet test Host.Tests --filter "BackgroundTaskEventPump\|TasksCommand"` | **53 passed / 0 failed** |
| P3 | `dotnet build NativeGui.Host.csproj` | 0 警告 0 错误（验证 `ToolTaskSnapshot` 新属性未破坏 GUI 消费方） |
| P3 | `dotnet test Hands.Shell.Tests --filter "AbsoluteTimeoutMiddleware\|RunningProcess"` | **10 passed / 0 failed** |
| P3 | `dotnet test Composition.Tests --filter "SessionToolMapMonitoringHostedService\|ToolTimeout"` | **12 passed / 0 failed** |

**已验证路径**：墙钟跳 3h 不产生到期；睡前硬上限提醒 + 睡 3h 唤醒首 tick 不杀；未送达硬上限提醒不杀且宽限后重投；`shell` 任务停止/快照；停止抛异常不发 `cancelled`；`ToolTaskHost` 活跃 11s + 挂起 3h 双口径且终态后不再增长。
**未验证路径（如实记录）**：真实合盖睡眠/唤醒（需要用户配合，CI 无法造）；TUI 面板点击 `x`；TUI 唤醒真机开轮；`/tasks kill` 真机回灌；GUI 面板。

## 9. 剩余项（未完成）

1. **真机睡眠验收（唯一必须由用户配合的项）**：合盖 ≥30 分钟，确认唤醒无 `<tool-expired>`、无进程被杀、TUI 出现"检测到系统睡眠"旁白。
2. **TUI 唤醒真机验证**：`TuiAgentWakeTarget` 已注册并编译通过，但尚未在真机观察后台事件能开一轮；需要实际跑长任务并等事件。
3. ~~GUI `DshJobService` 接 Shell~~ —— 已补齐（2026-12-03，见 P2 末条与 ADR 0177 §9.3）。
4. ~~TUI 面板耗时字段~~ —— 已补齐（2026-12-03）：`background_task` 桥协议加 `detail`（null 不输出，旧 TUI 逐字节兼容），
   shell 走 `SessionToolMap` 活跃口径、托管工具走快照 `Elapsed/Suspended`，fork/teammate 无来源就不写；
   面板只对运行中条目追加 `· 已运行 3m12s（其中睡眠/挂起 2h0m 未计入）`，措辞与 5s 门槛收在
   `BackgroundEventTexts.TaskRuntime`（ADR 0177 §9.6）。
5. **`killed_without_decision` 指标**：送达门控落地后不存在"未决策即杀"路径，因此未单列；若未来加入超时强制终止，再补该计数。

