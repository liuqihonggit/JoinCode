# TASK311 — 会话级看门狗监控与缺陷收口

- 状态：done（2026-12-19）
- 上游：ADR 0227（会话级常驻监控 / 主动唤醒 / 控制面超时取消 / 会话清理）
- 目标：收口 TASK309 复核发现的四项缺口：看门狗只在查询内扫描、票据不可操作、控制面超时不取消底层调用、`CancelSession` 无生产调用点。

## 1. 任务清单

- [x] 新增 `IToolTaskWatchdogMonitor`（abstractions）与 `ToolTaskWatchdogMonitor`（Brain.Query）：
  - 独立扫描循环（`PerceptionSession.WatchdogMonitorIntervalMs` 参数，默认 5000ms）
  - 跨查询持有健康态/票据，CAS 首次迁移触发主动唤醒、开票、只读自动恢复
  - 终态关单并清状态；`TryGetStatus/ListStatuses/TryGetTicket/TryConfirmTicket/ClearSession`
- [x] `ToolTaskWatchdogSource` 改为投影器；旧构造保留自建监控兼容单测/独立宿主
- [x] `ToolTaskWatchdogMonitorHostedService`（Composition）+ `EngineSessionFactory` 启动接线 + 组装清单 YAML
- [x] `ToolTaskToolHandlers` 注入可选 `IToolTaskWatchdogMonitor`：列表/输出显示健康态与票据；cancel 确认 cancel、wait 确认 wait
- [x] `QueryEngine.InvokeForegroundAsync` 硬超时 linked CTS 取消底层调用并观察异常
- [x] 托管服务停止/释放时按会话调用 `IToolTaskHost.CancelSession` 并清空监控状态（幂等）；`/clear`、TUI 新会话、ChatService 翻页/清空同步接入 `CancelSession` + `ClearSession`
- [x] 单测：Monitor 主动唤醒/跨扫描状态/票据/关单/只读恢复；Handlers 票据展示与确认；控制面超时取消；HostedService 清理
- [x] 真机 5 秒模拟探针 + 全仓编译 + 门禁 + 文档更新

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ToolTaskWatchdogMonitor` 常驻扫描 + 跨查询状态/票据 | `ToolTaskWatchdogMonitorHostedService` / `ToolTaskWatchdogSource` | ✅ | ✅ 单测 6 条（含空闲循环 StartedTurn、跨查询投影共享、终态关单）+ 真机 `monitor loop started` / `mode=resident` |
| 首次阈值主动唤醒 `IAgentWaker`（ToolWarning / ToolHardLimit） | `AgentWaker` + `IAgentNotificationQueue` | ✅ | ✅ 单测主动唤醒 + HardLimit 入队；真机 `wake ... skipped reason=no-session`（CLI one-shot 无会话 id，HardLimit 入队兜底仍通过） |
| 票据状态在 `tool_task_list/output/wait/cancel` 可见/可确认 | `ToolTaskToolHandlers` | ✅ | ✅ 单测列表/输出展示 `health=escalated`、`ticket=escalation:*`、`awaiting_confirmation`；wait/cancel 依次确认 `wait`/`cancel` |
| 控制面硬超时取消底层调用 | `QueryEngine.InvokeForegroundAsync` | ✅ | ✅ 单测 `ControlTool_HardTimeout_CancelsUnderlyingInvocation` 断言底层 token 收到取消且返回超时错误 |
| 宿主收尾 `CancelSession` 生产调用 + 幂等 | `ToolTaskWatchdogMonitorHostedService` / `EngineSessionFactory` / `ClearCommand` / `EngineSession` / `ChatService` | ✅ | ✅ 托管服务单测（按会话去重 CancelSession、Stop/Dispose 幂等、清监控状态）；真机启动/停止日志 `[WATCHDOG] monitor loop stopped` / `monitor hosted service stopped` |
| 5 秒真机看门狗模拟 | `task309_watchdog_sim_probe.py` | ✅ | ✅ 15 checks 全过（resident loop、Suspect/Escalated 注入、证据、票据、HardLimit、关单） |

## 3. 验收记录（2026-12-19）

- 全仓编译：`pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed`
  → `通过：239 个项目，用时 01:44.77`（0 错误 0 警告）
- 单测：
  - `Brain.Other.Tests` 看门狗/恢复/执行位过滤 → `44 passed`
  - `Hands.ToolHandlers.Tests` 句柄面 → `11 passed`
  - `Composition.Tests` 托管服务 → `4 passed`
  - `Abs.Core.Tests` 参数目录 → `8 passed`
  - `Brain.Context.Tests` ChatService → `12 passed`
- 真机：`python non_deliverables_tools/scripts/task309_watchdog_sim_probe.py` → `[DONE] watchdog 5s simulation passed (15 checks)`，耗时 7.80s；run.log 含
  `[WATCHDOG] monitor loop started interval=200ms`、`wired ... mode=resident`、`suspect task=...`、`escalated ... ticket=escalation:...`、
  `HardLimit` 入队、`escalation closed ... state=Closed`、`monitor loop stopped`、`monitor hosted service stopped`。
- 门禁：ServiceClassification / PartCatalog / FeatureFlagCatalog / StyleGate / NullForgivingBudget / LineEndings / AdrNumbering /
  TaskNumbering / HonestyChecklist / Gen-UserReferenceDocs --check / Sync-OrgReferenceDocs --check / NoWarnCentralized /
  BuildCoverage / ArchitectureGate Validate 全部 exit 0。

## 4. 未验证/说明

- TUI 真正空闲会话 `StartedTurn` 真机路径未在本次 5 秒脚本中驱动（CLI one-shot 不注册 wake target，日志如实记录 `no-session`）；
  该分支由 `ToolTaskWatchdogMonitorTests.Start_Loop_ProactivelyWakesIdleSessionWithoutQuery` 与
  `Escalated_WhenWakeHasNoTarget_EnqueuesHardLimitNotice` 覆盖。
- `/clear`/新会话翻页的 `CancelSession` 调用以编译 + 托管服务单测覆盖，未另写交互式 TUI 脚本验收。