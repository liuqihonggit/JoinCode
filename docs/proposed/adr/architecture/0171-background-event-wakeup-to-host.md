# ADR 0171: 后台事件回注宿主 —— 唤醒投递的地址、去重与打断

- 状态: proposed（2026-11-30 起草；已实现决策 1「地址与去重」与决策 2「空闲唤醒（GUI 接线）」）
- 日期: 2026-11-30
- 决策者: 用户主导（明确诉求：万物皆后台之后，子代理/工具在运行期间必须能被动唤醒主代理，而不是只有"await 超时"这一个出口）
- 关联: [DSG054 §9「万物皆后台」](../../design/DSG054-主会话后台化Ctrl+B设计.md)（模型上游）· [ADR 0165](../../../implemented/adr/architecture/0165-everything-is-background-query-identity.md)（查询域身份，已实现）· [ADR 0172](../../../implemented/adr/architecture/0172-execution-ownership-background.md)（所有权，工具与子代理域）· [ADR 0153](../../../implemented/adr/architecture/0153-tool-timeout-wake-host-decision.md) · [ADR 0146](../../../implemented/adr/architecture/0146-steer-in-turn-injection-mailbox.md) · [ADR 0152](../../../implemented/adr/architecture/0152-session-tool-lifecycle-map.md) · [ADR 0106](../../../implemented/adr/data_core_selection/0106-subagent-stall-defense-in-depth.md)
- 影响面: `SessionToolMap` / `ToolLifecycleInfo` / `ToolTimeoutInfo`、`SystemActuatorCommandContext`、`ToolTimeoutNotifier`、`AgentServiceImpl.FireAgentCompleted`、`BackgroundNotificationHandler`

## 背景

模型不是本 ADR 提的：DSG054 §9 已定「查询从第一刻就是有身份的 task，前台只是订阅视图」，
查询域的身份与事件归因由 ADR 0165 阶段 0/1 落地（`queryId`、`Interrupt(queryId)`、`_backgroundQueries`）。

本 ADR 只补它**没有设计过的反方向链路**：后台的东西（工具进程、子代理）在运行期间，
如何主动把宿主叫醒。DSG054 §9 / 0165 解决的是"用户提交的查询如何成为后台 task"，
不解决"后台 task 完成后如何叫醒没有轮次在跑的宿主"。

现状经取证，四个断点：

1. **工具侧没有会话地址**。`SystemActuatorCommandContext.StartAsync` 里
   `var sessionId = SessionIdFactory.DefaultSessionId`（:113），工具注册到 `SessionToolMap` 时
   拿到的是常量默认会话；`ToolLifecycleInfo` 也没有 `SessionId` 字段。
   于是 `ToolTimeoutNotifier.NotifyWarningAsync` 只能去读 `SubAgentContext.Current?.SessionId`，
   而调用它的是 `SessionToolMap.StartMonitoring` 里的 `Task.Run`（:130）——该循环在
   hosted service 启动时创建，`ExecutionContext` 里没有子代理作用域。结果 sessionId 恒为 null，
   `ToolTimeoutNotifier.cs:27-29` 直接 `LogDebug` 返回。**0153 打了 ✅，线上是静默失效。**
2. **告警没有状态位**。`CheckTimeouts` 用 `else if (info.ShouldWarn(now))`，每 5s tick 都命中：
   一个跑 5 分钟的工具会往 steer 邮箱推约 54 条 `<tool-timeout-warning>`，下一步一次性全部进历史。
3. **注入 ≠ 唤醒**。steer 只在步首 drain（`QueryLoopMiddleware` 的 `OnIterationStart`）。
   工具执行期间宿主正阻塞在同一步的 `await` 上，没有步首。ADR 0153 决策要求"置位
   `_steerRequested` + Cancel 当前步"，实现里只做了 `Enqueue`；`RequestSteer` 的调用方只有
   「人给子代理发消息」两条（`AgentServiceImpl.cs:631/657`），与工具无关。→ 30s 的警告实际
   在工具返回（120s / 5min）时才被看到。
4. **后台完成只入队，不唤醒**。`FireAgentCompleted` → `_notificationQueue.Enqueue`
   （`AgentServiceImpl.cs:839`），消费点只有轮首/步首 drain，且 `QueryEngine.cs:294` 的续步
   条件只在「轮次还活着」时有意义。空闲轮次下任务完成 = 没人知道，直到用户下一条输入。
   `IAgentService.AgentCompleted` 事件全仓无订阅者。

此外 `SessionToolMap` 的键是 `bash:<命令前 50 字符>`（:78-79）：同一命令并发两次会互相覆盖，
`Unregister` 会把对方的注册项删掉。

## 决策

### 1. 地址优先：把会话身份进到数据形状里（本次实现）

- `ToolLifecycleInfo` 增加 `SessionId` / `InstanceId` / `WarnedAt`（**非位置参数**，`init` 属性，
  不改构造签名，12 个既有调用点零破坏）。
- `Key => InstanceId ?? ToolName`，`_tools` 改按 `Key` 索引；`Get` / `Unregister` / `KillByCommand`
  保留按 `ToolName` 查找的兼容路径（先按 Key 精确命中，再按名称扫描）。同一命令的并发实例因此可以共存。
- `StartAsync` 用 `SubAgentContext.Current?.SessionId` 填充归因用 `SessionId`，
  并在注册时生成 `InstanceId = "<ToolName>#<pid>"`；进程退出回调按 instanceId 注销。
- `ToolTimeoutInfo` 增加 `SessionId`，由 `SessionToolMap` 从生命周期条目带出；
  `ToolTimeoutNotifier` 优先用 `info.SessionId`，`SubAgentContext` 仅作兜底。
- `CheckTimeouts` 改为「阈值首次越过才返回」：命中时用 `TryUpdate` 原子写回 `WarnedAt`，
  并发多次调用只有一次能拿到该条。告警是建议性的，丢失一次不影响 KillThreshold 兜底。

**不做开关的理由**：这不是"功能行为"而是缺陷修复（重复投递 + 地址丢失），
开关化会把"静默失效"变成"可配置的静默失效"。

### 2. 统一投递：`IAgentWaker`（已实现，GUI 已接线，TUI 未接线）

```csharp
Task<WakeOutcome> WakeAsync(string sessionId, WakeReason reason, string text, CancellationToken ct = default);
```

**语义收敛**：只在「没有在途轮次」时开一轮。轮次在跑时返回 `RunningNoop`，**不投递**——
轮内注入归 `ISteerInputMailbox`，步首排空归 `IAgentNotificationQueue`，第三条通道会双投递。
这一条把 ADR 0146「注入」与本 ADR「唤醒」的边界钉死：注入负责"打断/插话"，唤醒负责"叫醒空闲"。

- 目标注册表：宿主按会话登记 `IAgentWakeTarget`（`IsTurnRunning` / `TryStartTurn`），投递方按会话寻址。
- 冷却：同 `(会话, 类别)` 500ms 窗口内只放行一次；计数 `StartedTurn/RunningNoop/Throttled/NoTarget/Rejected`。
- 生产点：`FireAgentCompleted`（`AgentServiceImpl`）经后台 actor 投递，不阻塞完成路径。
- 宿主接线：GUI `DshTurnRunner.TryWake` + `DshAgentWakeTarget`（`session/prompt` 首次受理时登记）。
- 工具侧同样分档：`ToolTimeoutNotifier` 先取投递结果 —— `StartedTurn` 不再进邮箱（文本已是新轮输入）、
  `RunningNoop` 落 steer 邮箱、`NoTarget/Rejected` 回退邮箱、`Throttled` 丢弃。这条解决了
  "工具被转到后台后宿主已收轮、告警永远躺在邮箱里"的孤儿问题（`Hook超时` 只剩 `await` 出口的原始症状）。
- TUI：`IReplEngine` 只有 `Submit`/`Interrupt`，没有 steer 通道，"忙"时开轮等于并发两条查询；
  必须等 TUI 补 steer 或明确"唤醒即新查询"的产品口径，暂不接。

必守：只在安全点消费（步首/轮首/工具边界）、`EventId` 去重、同类事件冷却、`Blocking/Progress` 分层。

### 3. 可打断：检查点下沉到工具边界（部分完成）

现状修正：`AbsoluteTimeoutMiddleware` 在 120s 上是**杀进程 + 返回续期引导**（`ResumeTimedOutTask`），
宿主并不会被无限阻塞，之前 ADR 里"最长尾是工具"的判断偏重了。真正的问题出在收割的范围：
按命令名全局匹配会误杀别的会话里的同名命令。已改为按 `(SessionId, AgentId)` 作用域过滤
（作用域取自工具执行中的 `SubAgentContext`，此处 AsyncLocal 有效）。
`Deferred`（转后台而非杀死）仍未做——它要改工具结果契约，需单独一轮。

`AgentBase.cs:431` 的检查点只在收到 chunk 时求值；工具执行期间没有 chunk，等于不存在。
后续需要在工具执行中间件（与 `AbsoluteTimeoutMiddleware` 同层）加显式检查，
CLI 工具走 `ISystemActuatorCommandContext.Interrupt()` 转后台并返回 `Deferred`，宿主下一步拍板。

### 4. 同步 fork 默认后台化（未实现，需先定"detach 谁负责收尾"）

`ForkExecutionMiddleware.cs:58` 的 `await ExecuteAsync` 是唯一完全不可唤醒的等待。
但在中途把 `context.IsBackground` 置 true 会触发 `ForkSubAgentManagerActor.cs:157` 再启动一次后台执行，
造成同一子代理跑两遍。因此需要引入独立的 `Detached` 状态（manager 只回 `Running`、不再启动），
并明确"detach 后由谁发完成通知"——目前同步路径的完成通知由 `AgentServiceImpl.FireAgentCompleted` 发起，
与后台路径不是同一入口，必须一起核对。这一项不是加个超时能解决的。

## 考虑过的替代方案

| 方案 | 放弃原因 |
|------|----------|
| 只靠 `await` 超时兜底，不做唤醒 | 超时是"等的人放弃"，不携带任何运行期信息；且工具 120s 才超时，等于放弃前半段决策权 |
| 复用 `IAgentNotificationQueue` 兼作唤醒 | 它是纯拉取桶、按 agentId 寻址、无会话维度；ADR 0146 已明确放弃复用 |
| 定时轮询 `SessionToolMap` / `GetRunningAgents` | N 个任务 × M 秒 = N/M 次/秒唤醒；ADR 0106 已否决 Timer 轮询 |
| 把 `SessionToolMap` 直接改成按会话分片的 DI 服务 | 涉及 `KillByAgent`、session 释放、`AbsoluteTimeoutMiddleware` 三处语义，必须与唤醒链路同批改；本次先补数据形状，分片留下一步 |
| 不改数据形状，继续从 `SubAgentContext` 取 sessionId | 监控循环不在该作用域内，取不到是必然，不是偶发 |

## 影响面与验收

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `ToolLifecycleInfo` 增 `SessionId/InstanceId/WarnedAt` + `Key` 索引（`SessionToolMap.cs`） | `SystemActuatorCommandContext.StartAsync` 注册、`KillByCommand`、`TryKillProcess` | ✅ | ✅ 单测（同命令并发实例共存 / 按实例注销不影响另一实例） |
| `CheckTimeouts` 只报一次（`WarnedAt` CAS 写回） | `SessionToolMap.StartMonitoring` 监控循环 | ✅ | ✅ 单测（连续两次 CheckTimeouts 第二次为空） |
| `ToolTimeoutInfo.SessionId` + `ToolTimeoutNotifier` 优先读 `info.SessionId` | `ToolTimeoutNotifier.NotifyWarningAsync` | ✅ | ⏳ 需真实 exe 手动验收（ADR 0080），单测仅覆盖分支 |
| `IAgentWaker`（空闲开轮，运行中不投递） | `FireAgentCompleted` 经后台 actor；GUI `DshTurnRunner.TryWake` + `DshAgentWakeTarget` | ✅ | ✅ 单测 9 条（无目标/在跑/空闲/冷却/跨类别/异常/注册表）+ GUI 2 条（空闲开轮、在跑拒绝） |
| `ToolTimeoutNotifier` 分档投递（空闲开轮 / 运行中进邮箱 / 无目标回退） | `ToolTimeoutNotifier.NotifyWarningAsync` / `NotifyKillAsync` | ✅ | ✅ 单测 5 条（邮箱回退/空闲开轮/运行中进邮箱/KillThreshold 开轮） |
| TUI 侧唤醒接线 | `EngineTurnClient` / `ReplShell`（需先补 steer 或定"唤醒即新查询"口径） | ❌ | ❌ |
| `KillByCommand` 按 `(SessionId, AgentId)` 作用域过滤 | `SessionToolMap.KillByCommand` ← `AbsoluteTimeoutMiddleware` | ✅ | ✅ 单测（同命令跨会话互不误杀） |
| 工具边界打断检查点（`Deferred` 结果） | 工具执行中间件 | ❌ | ❌ |
| 同步 fork 默认后台化（需 `Detached` 状态 + 收尾归属） | `ForkExecutionMiddleware` / `ForkSubAgentManagerActor` | ❌ | ❌ |
| `SessionToolMap` 按会话分片 | `ServiceRegistration.Bridge`、session 释放 | ❌ | ❌ |

## 后果

- 正面：工具生命周期第一次具备可从监控循环外部正确寻址的会话身份；告警不再刷屏；
  同一命令的并发实例不再互相覆盖；`ToolTimeoutNotifier` 的失败分支从"永远"降级为"仅历史无归因条目"。
- 负面/未解决：唤醒投递、空闲开轮、工具边界打断、fork 后台化均未落地——本 ADR 目前只把
  地基补到"能寻址"，闭环仍缺。
- 观测：需要在 `posted/delivered/coalesced/dropped` 四个计数器落地后再谈验收；
  当前所有"跳过"分支仍是 `LogDebug`，线上不可诊断。
