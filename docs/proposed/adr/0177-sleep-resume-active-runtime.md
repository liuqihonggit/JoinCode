# ADR 0177: 睡眠/唤醒下的活跃时长口径与处决权约束

- 状态: **accepted**（P0/P0.5/P1/P2/P3 主路径已落地；2026-12-03 补齐六条需求复查发现的三处缺口：未送达兜底、GUI 睡眠旁白、面板三类任务覆盖，见 §9；真机睡眠验收仍为后续观测项）
- 日期: 2026-12-02
- 决策者: 用户（口径：睡眠不消费运行预算；唤醒后由发起任务的 AI 决策是否终止；用户必须看得见"AI 已知情"；用户必须能在前台掐死后台任务）
- 上游: [DSG054 §9「万物皆后台」](../design/DSG054-主会话后台化Ctrl+B设计.md)
- 关联: [ADR 0171](0171-background-event-wakeup-to-host.md)（唤醒投递）、[ADR 0172](0172-execution-ownership-background.md)（执行权归后台）、[ADR 0173](0173-tool-execution-semantics-registry.md)（工具执行语义）
- 影响面: `SessionToolMap` / `ToolLifecycleInfo` / `ToolTimeoutInfo`、`SystemActuatorCommandContext`、`AbsoluteTimeoutMiddleware`、`AgentServiceImpl.SubAgentExpiry`、`ShellToolHandlers` 展示、native_tui `IAgentWakeTarget`、后台任务统一停止入口

## 0. 问题：睡眠被当成"运行"

现有链路的"运行时长"全部是墙钟差值，没有"活跃时长"概念：

| 位置 | 代码 | 口径 |
|---|---|---|
| 生命周期判定 | `ToolLifecycleInfo.ShouldWarn/ShouldKill`（`SessionToolMap.cs:69-75`） | `now - StartTime`（`DateTime.UtcNow`） |
| 硬上限 | `EffectiveHardDeadline`（`SessionToolMap.cs:321-322`）+ `CheckHardLimits`（`:367-390`） | 绝对时刻 + 墙钟宽限 |
| 命令超时 | `SystemActuatorCommandContext` 的 `Timer`（`:85-91`） | 墙钟定时器 |
| 绝对超时 | `AbsoluteTimeoutMiddleware` 的 `Task.Delay`（`:63-75`） | 墙钟定时器 |
| 子代理到期探测 | `AgentServiceImpl.ProbeSubAgentExpiryAsync`（`:796`） | `Task.Delay(15min)` |
| 展示 | `FormatRunningProcessesSection`（`ShellToolHandlers.cs:264-281`）、`ToolTaskHost.ToSnapshot`（`:198-211`） | 墙钟差值 |

而"后台任务期间系统可以睡"是当前设计的默认结果：`PreventSleepScope.DetachTo(context.ResultTask)`（`SystemActuatorBase.cs:244-256`）在**转后台那一刻**就释放防睡眠锁，因为 ADR 0172 把 `ResultTask` 改成"转后台即完成"（`SystemActuatorCommandContext.cs:232-241`）。

于是出现如下时间线（睡 3 小时后唤醒）：

1. 第一个 5s tick：`now - StartTime = 3h` → 投递 `<tool-expired>`（文案写"已运行 10800 秒"）。
2. 同 tick：`now >= StartTime + 30min` → 投递 `<tool-hard-limit>`。
3. 若睡前已提醒过硬上限，`now - HardWarnedAt >= 2min` 在首 tick 成立 → **≤5s 直接杀**；否则 2 分钟后杀。
4. `AbsoluteTimeoutMiddleware` / 命令 timer / 子代理探测同时在唤醒时到期 → 立即转后台 / 投递假"已运行 15m"。
5. TUI 未注册 `IAgentWakeTarget`（ADR 0171 表 `:121` 标 ❌）→ 通知进邮箱无人开轮 → 用户无感。

**结论：不是"少一条提示"，而是判定口径错了。** 睡眠不是运行，唤醒不是到期。

## 1. 决策一：预算只被"活跃推进"消费

新增 `IActiveRuntimeClock` / `ActiveRuntimeClock`（`Abstractions.Primitives.Clock`）：

- `Active`：累计"进程真正被调度"的时长，阈值判定唯一口径。
- `Suspended` / `WallRollbacks` / `LastGap`：观测与展示。
- `Advance(expectedInterval)`：每次监控 tick 推进一次，返回本次检测到的时间缺口。

挂起判据采用**双判据**，不依赖 QPC 在睡眠期间是否走字：

1. `monoDelta - expectedInterval > SuspendThreshold`（单调钟自己跳了一大截，覆盖"QPC 包含睡眠"的平台）；
2. `wallDelta - monoDelta > SuspendThreshold`（墙钟多走了一截，覆盖"QPC 睡眠期间停走"的平台）。

命中任一 → 本 tick 的 `Active` 增量为 0，缺口计入 `Suspended`。

配套规则：

- `ToolLifecycleInfo` 记录注册时的 `ActiveAnchorMs`；所有阈值判定用 `Active - ActiveAnchorMs`。
- `HardDeadline`（绝对时刻）改为 `HardLimitExtension`（活跃增量）；`HardWarnedAt` 改为 `HardWarnedActiveMs`。
- 续期（`shell_background_extend`）加在活跃上限上，清 `HardWarnedActiveMs`。
- 没有历史样本（`IToolDurationHistory` 无记录）**不得**成为收紧判定的理由；默认预算不变，只在提示里如实标注"无样本"。

**明确不做：不为后台任务长期阻止睡眠。** 合盖/休眠无法靠 `ES_SYSTEM_REQUIRED` 拦截，长期阻止睡眠还会带来风扇、耗电与用户预期问题。正确做法是让预算理解"睡着的机器没在干活"。

## 2. 决策二：墙钟只做显示

- 判定面禁用 `DateTime` 差值；墙钟只用于审计时间戳与 UI 展示。
- `wallDelta < 0`（回拨/NTP 校时）→ 计 `WallRollbacks`，该 tick 只按单调钟推进，不缩短也不延长预算。
- `wallDelta` 前跳但 `monoDelta` 正常 → 按挂起处理（不计入预算），宁可少杀不可误杀。
- 展示同时给两个口径：`活跃 8m（挂起 3h12m）`，避免用户和模型把睡眠读成运行。

## 3. 决策三：未送达不处决

ADR 0172 已经把"到期"改成给主代理的决策事件，但"发出去了"不等于"代理收到了"：

- `IToolTimeoutNotifier` 三个通知方法返回 `ToolNoticeReceipt`（`Delivered` / `Undeliverable`），投递结果回填到 `ToolLifecycleInfo.DecisionDelivered` + `DecisionDeliveredAt`。
- 硬上限处决的前置条件改为：**决策事件已送达** + 送达后活跃宽限期已过。
- `Throttled` / `NoTarget` / `Rejected` / 无 waker → 一律 `Undeliverable`：永不自动处决；按活跃宽限期重投（每过一个宽限期重投一次，不每 tick 刷屏）。
- 提示文案带出：发起者 `agent`、活跃时长、挂起时长、历史样本有无。这样"发起这个任务的 AI"能在新一轮里独立判断是否终止。

## 4. 决策四：唤醒后按活跃重算，不做"集体到期"

`SessionToolMap` 每 tick 先 `Advance`，检测到缺口时走一次恢复对账：

1. 记录挂起缺口，所有条目的活跃预算按新锚点继续累计；
2. 校验每个 PID 仍存活（睡眠期间被系统回收的直接注销），避免对已不存在的进程重复提醒；
3. 用户侧由一条 `system_notice` 汇总告知"检测到睡眠、已从活跃计时剔除"；模型侧仍按任务投递（一条汇总事件需要新的通知面，暂不合并）；
4. 已到期的条目在本次对账中**不产生** `expired`，等下一轮按活跃时长重新判定。

## 5. 决策五：前台停止统一入口

现状三条路互不相通：

- TUI 面板 `x` → `BackgroundTaskEventPump.StopTaskAsync` 只处理 fork/teammate（`:117-123`），Shell 后台任务既不在面板也停不了；
- `/tasks kill` 能停 Shell，但不回灌主代理（`TasksCommand.cs:104-110`）；
- GUI job 面板只覆盖 agent + `tooltask-*`（`DshJobService.cs:61-68`）。

统一为"前台停止入口"：`BackgroundTaskEventPump.StopTaskAsync` 增 `shell` kind，直接落 `ISystemActuatorRegistry.CancelTaskAsync(task_id)`；快照把 `Running` 的 shell 任务推进同一面板。
只有引擎返回"已停止"才发 `cancelled` 终态并回灌 `<background-cancelled by="user">`；失败保留 running，不谎报。
TUI 面板与 CLI bridge 通过 `ISystemActuatorRegistry` 注入泵；`/tasks kill` 复用同一 `CancelTaskAsync`。

## 6. 备选与否决

| 备选 | 否决理由 |
|---|---|
| 唤醒时直接杀 | 销毁睡眠前已有的进度，正是"重跑等于清零"要避免的 |
| 唤醒时重置 `StartTime` | 丢失真实累计，用户看不到"到底跑了多久" |
| 只做墙钟回拨钳制 | 睡眠是向前跳，钳制方向反了，仍会误杀 |
| 后台任务全程阻止睡眠 | 合盖拦不住；长期占电、风扇响，用户预期也不对 |
| 只改 `SessionToolMap` | `AbsoluteTimeoutMiddleware`/timer/子代理探测仍会在唤醒时假到期 |

## 7. 后果与验收

- 睡眠 3h 后唤醒：`<tool-expired>` 不再产生；活跃预算继续从上一次推进处累计。
- 无历史样本：默认预算不收紧；提示明确"无样本"。
- 用户可见：TUI 经 `IActiveRuntimeClock.SuspendedDetected` → `SystemNotice` 上屏"检测到系统睡眠/挂起 X：已从活跃计时中剔除，任务不会因睡眠被判超时"；GUI 恢复旁白仍待补。
- 前台停止：TUI 面板 `x` / `/tasks kill` / CLI bridge 共用 `ISystemActuatorRegistry.CancelTaskAsync`；只有真正停止成功才发 `cancelled` 并回灌"用户已取消"。
- 观测：`suspend_gaps`、`expired_suppressed_by_suspend`（已加）；`killed_without_decision` 在当前门控下应恒为 0，暂不单列。
- 单测：单调钟停走、双钟同跳、墙钟回拨、正常推进四种场景；`SessionToolMap` 墙钟跳 3h 不产生到期；硬上限提醒未送达不杀、送达后宽限过完才杀。

## 8. 未决数值

`HardLimit` 30min（活跃）、`GracePeriod` 2min（活跃）、`SuspendThreshold` 60s —— 均为可配默认，需真机睡眠验证后拍板。

## 9. 六条需求的落地对账（2026-12-03）

按"每条承诺各走一遍实现"复查，发现三处**不报错但没真正做到**的地方，已逐条补上。

| # | 需求 | 落地状态 | 证据 |
|---|---|---|---|
| 1 | 运行时长的保护；没有历史记录时怎么办 | ✅ | `ActiveRuntimeClock` 双判据识别缺口，活跃不增；`ToolDurationHistory` 落盘跨会话存活，无样本回退 3min 并写明"本次结束后会被记住" |
| 2 | 时间倒退屏蔽 | ✅ | `AdvanceCore` 中 `wallDelta < 0` 只累加 `WallRollbacks`，活跃与预算都不动 |
| 3 | 让发起任务的 AI 决策是否终止 | ✅ | 硬上限先投递归底提醒，带送达回执；只有 `Delivered` 才在宽限后处决 |
| 4 | 为避免卡死有哪些工作 | ✅（本轮补齐） | 睡眠恢复对账 `ReapDeadProcesses`；停止失败不谎报；**未送达兜底**（见 9.1） |
| 5 | 主动告知用户"AI 已感知" | ✅（本轮补齐 GUI） | TUI 与 GUI 共用 `BackgroundEventTexts.SuspendedNotice`；GUI 经 `session/notice` 广播（见 9.2） |
| 6 | 用户可从前台掐死后台任务 | ✅（本轮补齐覆盖面） | TUI/CLI 泵 + GUI 面板都覆盖 fork/teammate/shell/托管工具四类（见 9.3） |

### 9.1 未送达兜底：结束"永不处决"（缺口 A）

`DecisionDelivered=false` 时"绝不静默处决"没有上界：会话已关闭、唤醒目标不存在、通知器缺失这三种情况，
条目只会每 2 分钟活跃重投一次提醒，进程一直跑到机器重启 —— **防卡死的设计反过来成了卡死来源**。

- 新增 `UndeliveredFallback`（默认 **60 分钟活跃**）：首次发提醒时记下未送达起点，送达即清空；
- 未送达且超窗 → 进 `SessionToolHardLimits.ToKillUndelivered`（与"决策后到期"的 `ToKill` 分开）；
- 处决前写 warning 日志（窗口 / 工具 / 实例 / PID / 会话），并单独记 `hard_killed_undelivered`，
  让"通道坏了"与"主代理看过提醒后仍选择继续等"在事后能分开读；
- 睡眠不消耗这个窗口（按活跃时长），`shell_background_extend` 续期会重置它。

为什么不算"静默处决"：这条路径只有在线路确实断了（重投 N 次都送不出去）时才走到，
而且它留下的痕迹（warning + 独立计数）比"机器被一个孤儿进程占着"更容易被运维发现。

### 9.2 GUI 睡眠旁白（缺口 B）

TUI 在 `EngineSession` 订阅 `Clock.SuspendedDetected` 并上屏；GUI 里此前一条订阅都没有，
用户在 GUI 里睡醒后什么提示都收不到，只能看着"任务已运行 3 小时"猜是不是要超时了。

- 措辞收敛到 `BackgroundEventTexts.SuspendedNotice/SleepGap`：同一个疑问不该在两个界面得到两套说法；
- `IJccChatSession.SuspendedDetected`（默认空实现）→ `JccChatSession` 订阅时钟并转发，`DisposeAsync` 退订；
- `DshHostServices` 广播 `session/notice` 到所有打开的会话（用户可能已经切走了）；
  重复 `AttachEngine` 先解绑旧引擎，避免同一件事播两遍；
- `DshTurnRunner` 的 `SystemNotice` 分支不再只写日志 —— 轮内睡眠/运行时告警终于能被前端看到；
- 面板同时把睡眠写进每一行：`已运行 10m0s（其中睡眠/挂起 3h0m 未计入）`。
  低于一个 tick（5s）的差值只是"墙钟比活跃多走了一点"的噪声，不展示。

### 9.3 前台面板覆盖三类任务（缺口 C）

面板原先各覆盖一半：TUI 只列 fork/teammate/shell（看不到 0173 的托管工具任务），
GUI 只列后台代理 + 托管工具任务（看不到 shell 进程）。**没有一个界面能停全部。**

- TUI/CLI 任务泵：新增 `BackgroundTaskKinds.Tool` 与 `IToolTaskHost` 注入；快照列 running 的托管任务，
  停止走 `TryCancel`；已终态的不受理（不能把"本来就结束了"说成"已停止"）；
- GUI 门面：`GetBackgroundShellTasksAsync` / `StopBackgroundShellTaskAsync` 接 `SessionToolMap`；
  归因不明的条目也列（宁可多看到一条，也不要"机器上确实在跑但面板永远没有"）；
  停止与列表同口径按会话校验，跨会话一律拒绝；
- `SessionToolMap.TryStop`：按实例键杀进程树，计数走 `user_cancelled` 而不是 `decided_stop` ——
  后者是主代理的决定，混在一起会让"决策权是否交回主代理"这个指标失真；
- `DshJobService` 三类任务同一张表；shell 用 `kind=bash`（前端已知取值，
  自造 kind 会被前端过滤，等于又看不见）；`KillAsync` 拆成 agent/tool/shell 三个卫语句分支；
- `ToolTaskStatusWords.Elapsed` 补小时档：睡眠常以小时计，`180m0s` 会让用户自己换算，
  正好违背这行文字存在的目的。

### 9.4 仍然剩余

- **真机睡眠验收**：需要一次真实的合盖/唤醒（或 `powercfg` 触发的 S3），当前只有单测与假时钟覆盖；
- **`HardLimit` / `GracePeriod` / `UndeliveredFallback` 三个数值**：仍为可配默认，等真机观测后拍板；
- **GUI 侧 `session/notice` 的渲染**：前端是打包的 DSH 客户端，本地无法确认它对自定义事件的表现；
  面板里的睡眠标注不依赖前端配合，是这一条的兜底可见面。
