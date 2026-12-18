# 0227. 会话级常驻看门狗监控、主动唤醒与缺口收口

- 状态：accepted（2026-12-19 实现，TASK311）
- 日期：2026-12-19
- 上游：[ADR 0224](0224-tool-task-watchdog-and-health-fsm.md)、[ADR 0225](0225-tool-task-watchdog-evidence-probes-recovery-and-escalation-ticket.md)、[ADR 0221](0221-all-background-admission-and-bounded-wait-hook.md)、[ADR 0220](../../component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md)、[ADR 0172](0172-execution-ownership-background.md)
- 影响面：`ToolTaskWatchdogMonitor` / `IToolTaskWatchdogMonitor`、`ToolTaskWatchdogSource`、`ToolTaskWatchdogMonitorHostedService`、`ToolTaskToolHandlers`、`QueryEngine`、`EngineSessionFactory`、组装清单与参数

## 1. 行为流程图

```mermaid
flowchart TD
    A["ToolTaskHost 后台任务 Running"] --> B["会话级常驻 ToolTaskWatchdogMonitor 定时扫描（跨查询存活）"]
    B --> C{"活跃时长阈值"}
    C -->|">= Suspect"| D["首次 Suspect：健康态 Diagnosing + WakeAsync(ToolWarning)"]
    C -->|">= Escalate"| E["首次 Escalated：升级票据 AwaitingConfirmation"]
    E --> F["WakeAsync(ToolHardLimit)；未开轮时入队 HardLimit 兜底"]
    E --> G["只读幂等 + 重试未满：TryRestart 重启并重挂完成唤醒"]
    D --> H["步首 PerceptionSource 投影当前健康态/证据/票据"]
    E --> H
    B --> I["任务终态：确认并关单，清监控状态"]
    B --> J["宿主收尾：停止循环 + 按会话 CancelSession 清理"]
```

## 2. 决策

- **D1 — 看门狗从“查询内感知源”提升为“宿主级常驻监控”。**
  旧实现每次查询新建 `ToolTaskWatchdogSource`，健康状态与票据随查询销毁；AI 空闲时无人扫描，后台任务挂死不会主动汇报。
  新实现 `ToolTaskWatchdogMonitor` 作为 DI 单例由 `ToolTaskWatchdogMonitorHostedService` 启动独立扫描循环（有界 `PeriodicTimer` 语义，间隔由
  `PerceptionSession.WatchdogMonitorIntervalMs` 控制，默认 5 秒），跨查询持有 `taskId → 健康态/票据/恢复备注`；
  `ToolTaskWatchdogSource` 退化为步首投影器，查询内调用同一 `ScanEventsAsync`，不重建状态、不重复开票。
  兼容独立宿主/单测：`ToolTaskWatchdogSource` 旧构造函数仍可自建一个未启动循环的监控实例。
- **D2 — 主动唤醒走既有 `IAgentWaker`，不新增旁路通道。**
  首次 Suspect 调 `WakeAsync(ToolWarning)`；首次 Escalated 调 `WakeAsync(ToolHardLimit)`。
  - 空闲会话返回 `StartedTurn`：文本随新轮输入送达，不再重复入队；
  - 活跃查询（`RunningNoop`）：由步首感知投影送达；Escalated 仍按 ADR 0225 入队 `HardLimit` 保留断感知兜底；
  - Suspect 只在感知被关闭且未开轮时入队 `Warning`，避免活跃会话同一事件双份文本；
  - 无会话 id（如 CLI one-shot）或无唤醒器时写 `[WATCHDOG] wake ... skipped reason=no-session|waker-missing` 诊断，
    升级仍走 `HardLimit` 入队兜底，不把无法唤醒误报为已唤醒。
  - 主动唤醒/开票/入队只在首次状态迁移发生（CAS 保证），重复扫描不重复播报。
- **D3 — 升级票据成为可操作面，不新增第五个控制工具。**
  `IToolTaskWatchdogMonitor` 在 abstractions 暴露只读状态/票据查询与确认：
  `tool_task_list` 追加健康态/票据；`tool_task_output`/`wait` 的 Running 描述带票据与建议动作；
  `tool_task_cancel` 成功后确认票据动作 `cancel`，`tool_task_wait` 对等待中票据确认 `wait`。
  票据仍由任务终态自动确认并关单（Completed/Failed/Cancelled）。
- **D4 — 控制面硬超时联动取消底层调用。**
  `InvokeForegroundAsync` 为硬超时创建 linked `CancellationTokenSource` 传给 `InvokeToolAsync`；超时后取消该源并观察被取消任务异常，
  不再出现“前台已返回超时但控制工具仍在后台空转”的悬空调用。
- **D5 — 会话收尾清理接入生产路径。**
  `ToolTaskWatchdogMonitorHostedService.StopAsync/Dispose`（幂等）停止监控循环，遍历 `IToolTaskHost.List()` 的会话 id
  调 `CancelSession`（取消在跑任务并清条目），随后清空监控状态；修复 `CancelSession` 只有实现与测试、无生产调用点的缺口。
  会话翻页/清空路径（`/clear` 的 `ClearCommand`、TUI `EngineSession.StartNewConversationAsync`、`ChatService.StartNewConversationAsync/ClearHistoryAsync`）
  同步调用 `IToolTaskHost.CancelSession(oldSessionId)` 与 `IToolTaskWatchdogMonitor.ClearSession(oldSessionId)`，
  避免长驻进程里旧会话终态条目与看门狗状态跨会话残留；`EngineSessionFactory` 在聊天服务路径显式启动看门狗托管服务（与 SessionToolMap 同点）。

## 3. 替代方案（已拒绝）

| 方案 | 拒绝原因 |
|---|---|
| 把所有看门狗状态放进 `PerceptionSession`，提示词层面说“要主动” | 会话空闲时没有查询循环，永远不会扫描，违背“后台看门狗主动汇报” |
| 新建定时线程直接调 `Process.Kill` | 违反 ADR 0172/0224“执行权归 AI/用户，到期只提示不自动杀” |
| 新增 `watchdog_status/confirm` 工具 | 控制面工具越多越容易误用；扩展现有 `tool_task_*` 输出与取消/等待语义即可闭环 |
| 超时后只把任务丢给 `ContinueWith` 不管 | 后台残留控制调用继续占用资源且异常不可观察 |

## 4. 验收判据

- 单测：看门狗监控在无查询时可跨阈值唤醒（`StartedTurn`）、状态/票据跨扫描存活、终态关单清理、只读重启一次且不重复；
  控制面硬超时取消底层令牌；`ToolTaskToolHandlers` 能显示健康态/票据并按 cancel/wait 确认；
  托管服务停止时对每个会话调用 `CancelSession` 且幂等。
- 真机：`non_deliverables_tools/scripts/task309_watchdog_sim_probe.py` 5 秒模拟继续全断言通过（Suspect→Escalated→票据→邮箱→关单）。
- 门禁：`Build-AllDomains -Changed` 0 错误 0 警告；仓库相关 Verify 门禁全绿。