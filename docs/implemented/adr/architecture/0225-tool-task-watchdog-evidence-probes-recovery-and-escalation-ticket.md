# 0225. 看门狗证据探针、只读受限自动恢复与升级票据状态机

> 根因：ILockWaitProbe / INetworkReconnectProbe 由组装清单登记真实实现；看门狗拿不到探针时证据写lock=unknown / network=unknown，不伪造 0 值。探针计数全部来自真实路径：InProcessLeaseRegistry.ClaimAsync首次占位失败、CrossProcessLock.AcquireAsync 首次租约创建失败、RemoteClientManager.ReconnectWithBackoffAsync的每次重连尝试/成功/失败/放弃。
> 触发条件：涉及「看门狗证据探针、只读受限自动恢复与升级票据状态机」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-19 实现，TASK309）
- 日期：2026-12-19
- 上游：[ADR 0224](0224-tool-task-watchdog-and-health-fsm.md)、[ADR 0220](../../component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md)、[ADR 0221](0221-all-background-admission-and-bounded-wait-hook.md)
- 影响面：`ToolTaskWatchdogSource`、`ToolTaskRecoveryAdvisor`、`ToolTaskRecoveryExecutor`、`ToolTaskEscalationStateMachine`、`IToolTaskHost.TryRestart`、`ILockWaitProbe`、`INetworkReconnectProbe`、`IAgentNotificationQueue.PendingCount`、`InProcessLeaseRegistry` / `CrossProcessLock`、`RemoteClientManager`、`QueryEngine.CreatePerceptionSession`、组装清单与开关参数

## 1. 行为流程图

```mermaid
flowchart TD
    A["后台任务 Running"] --> B{"停滞时长 >= 升级阈值 ?"}
    B -->|否| C["Suspect：注入证据 + 恢复建议（仅建议）"]
    B -->|是| D["Escalated：开升级票据 AwaitingConfirmation"]
    D --> E["证据: 进度/shell/MCP/邮箱深度/锁等待/网络重连"]
    D --> F{"幂等分类 + 建议动作"}
    F -->|"只读且 Retry 且尝试次数未满"| G["取消旧任务 + 同上下文重启新任务 Attempt+1，重新登记完成回灌"]
    F -->|"写入/未知/外部组"| H["只升级不自动执行：通知进异步邮箱（task_id/ticket/action/allowed）"]
    G --> I["新任务完成/失败/取消 -> 票据 Confirmed + Closed"]
    H --> J["AI/用户确认处置 -> 票据 Confirmed -> 终态关闭"]
```

## 2. 决策

- **D1 — L3 探针是可选的进程级只读统计，未装配明确写 `unknown`。**
  `ILockWaitProbe` / `INetworkReconnectProbe` 由组装清单登记真实实现；看门狗拿不到探针时证据写
  `lock=unknown` / `network=unknown`，不伪造 0 值。探针计数全部来自真实路径：`InProcessLeaseRegistry.ClaimAsync`
  首次占位失败、`CrossProcessLock.AcquireAsync` 首次租约创建失败、`RemoteClientManager.ReconnectWithBackoffAsync`
  的每次重连尝试/成功/失败/放弃。
- **D2 — 邮箱证据从布尔升级为深度。** `IAgentNotificationQueue` 增加 `PendingCount`（跨桶总条数），
  证据写 `agent-mailbox=pending depth=N` / `agent-mailbox=empty depth=0` / `agent-mailbox=unknown`。
- **D3 — 看门狗只对「只读幂等 + 升级态 + 尝试次数未满」执行受限自动恢复。**
  `ToolTaskRecoveryAdvisor.Classify` 三档：`ReadOnly`（名称含读标记且不在 shell/mcp 组）、
  `Retryable`（shell/mcp 组，取消/换工具后由 AI/用户重新发起）、`NonRetryable`（写入/未知）。
  只有 `ReadOnly` 且 `Recommend == Retry` 会调用 `ToolTaskRecoveryExecutor.TryRecover` →
  `IToolTaskHost.TryRestart`（先取消旧任务，再用同一启动上下文与执行体启动新条目，`Attempt+1`，
  生命周期状态机新建、进度汇点重新绑定）；重启后经回调重新登记完成回灌，避免结果无人接收。
  写入/未知/外部组永不自动重试，通知与事件文本明确写“写入/未知类仅建议，不自动执行”。
- **D4 — L5 升级走票据状态机。** `ToolTaskEscalationStateMachine`：`None → AwaitingConfirmation → Confirmed → Closed`
  （`Confirm` 仅在等待确认态合法；`Close` 在等待确认/已确认态合法）。Escalated 首次开票据
  `escalation:{taskId}`，异步邮箱 `HardLimit` 通知 XML 带 `task_id` / `ticket` / `action` / `allowed` 与完整证据文本；
  任务终态（Cancelled/Completed/Failed）按可观察结果自动确认并关单，也提供 `TryConfirmTicket` 给后续 UI/工具显式确认。

## 3. 替代方案（已拒绝）

| 方案 | 拒绝原因 |
|---|---|
| 看门狗对所有卡住任务自动重试 | 写入类双写/半写风险；工具幂等性当前只有名称与组启发，不能假设未知工具可重试 |
| 自动取消并重启 shell / MCP 任务 | shell 命令副作用未知，MCP 涉及远端状态；只保留取消/换工具建议 |
| 无探针时返回 0 计数冒充“健康” | 会把“没有证据”误读成“没有等待/没有重连”，违反诚实证据要求 |
| 把票据确认做成阻塞式人工确认弹窗 | 会重新引入前台卡住风险；采用异步邮箱 + 状态机，AI/用户处置后下一轮观测确认 |

## 4. 开关与参数

| 开关 / 参数 | 默认 | 作用 |
|---|---|---|
| `JCC_WATCHDOG_AUTO_RECOVERY`（`ToolWatchdogAutoRecovery`） | `true` | 只读任务受限自动恢复总开关；显式 false 时退化为只给建议 |
| `PerceptionSession.WatchdogRecoveryMaxAttempts` | `2` | 最大尝试次数（含首次）；达到后只升级不重启 |
| `JCC_TOOL_WATCHDOG` | `true` | 看门狗总开关（ADR 0224） |
| `PerceptionSession.WatchdogSuspectMs` / `WatchdogEscalateMs` | `300000` / `3600000` | 怀疑/升级阈值（ADR 0224） |

## 5. 验收

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ILockWaitProbe` + `FileLockWaitProbe`（真实等待计数） | `QueryEngine.CreatePerceptionSession` → `ToolTaskWatchdogSource` | ✅ | ✅ 单测 `FileLockWaitProbeTests`（真实租约争用超时 → waits/timeouts/max 增长）；单测 `Collect_LockAndNetworkProbes_IncludeEvidence` |
| `INetworkReconnectProbe` + `McpReconnectProbe`（真实重连计数） | 同上 | ✅ | ✅ `Mcp.csproj` 编译 + `Collect_LockAndNetworkProbes_IncludeEvidence`（探针值注入）；真实重连路径未在单元测试触发（如实记录） |
| `IAgentNotificationQueue.PendingCount` | `ToolTaskWatchdogSource.DescribeMailbox` | ✅ | ✅ `Collect_ShellAndMailboxEvidence_IsIncludedInAlert` 断言 `depth=3` |
| 幂等分类三档 `Classify` | `ToolTaskRecoveryExecutor` / 看门狗 | ✅ | ✅ `ToolTaskRecoveryAdvisorTests`（只读/写入/shell/mcp） |
| `ToolTaskRecoveryExecutor` + `IToolTaskHost.TryRestart` | `QueryEngine.BuildWatchdogRecovery` → 看门狗 `OnEscalated` | ✅ | ✅ `ToolTaskWatchdogSourceTests.Collect_EscalatedReadOnlyTask_AutoRestartsWithExecutor` / `Collect_EscalatedWriteTask_NeverAutoRestarts`；`ToolTaskHostTests.TryRestart_*`；真机接线 `recovery=True`；真实只读卡死自动重启 ❌（命名管道被 read UNC 防护拒绝，未构造出真实只读阻塞样本） |
| 升级票据状态机 + 通知 XML（task_id/ticket/action/allowed） | `ToolTaskWatchdogSource.OnEscalated` / `CloseEscalation` | ✅ | ✅ 单测 `Collect_EscalatedTask_RaisesTicketWithConfirmAndClose`、`EscalationStateMachine_FollowsRaiseConfirmClose`；真机 5 秒模拟实际触发 `ticket=escalation:tooltask-...` → 邮箱 `kind=HardLimit` → `state=Closed`（TASK309 §10） |
| 真实长任务（1 小时 / 并行取消 / 写入中途取消） | — | ❌ | ❌ 未跑满 1 小时；5 秒模拟（阈值参数化）已真机覆盖看门狗主链路，见 TASK309 §10；写入中途取消仅有原子写入回归单测 |
