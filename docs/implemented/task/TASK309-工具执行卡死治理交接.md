# TASK309 — 工具执行卡死治理交接

- 状态：handover（2026-12-19，未完成）
- 上游：ADR 0221（全后台）、ADR 0224（健康看门狗）、ADR 0220（调用生命周期）
- 目标：指定停止、卡死治理、状态机 + 策略链，全部可验证，不用单测冒充真实长任务。

## 1. 当前分支与 PR 状态

- 工作区：`D:/project/w1`，分支 `w1`。
- 最新主干：`f9a8f1c50`（PR #1096 清理存量门禁已合并）。
- 本地 `w1`：`8704a0e55`（L2 进度心跳 + L3 证据链 + 原子取消回归 + L4 恢复建议已提交）。
- 已合并 PR：#1095 看门狗、#1096 存量门禁清理。
- 当前没有打开的 PR；`w1` 比 `origin/main` 多 L2/L3/原子/L4 提交，尚未开新 PR。

## 2. 已完成并验证

### L1 非阻塞准入

- `JCC_ALL_BACKGROUND` 默认开启；
- 非 `control` 业务工具 `Task.Run` 启动；
- 50ms 短捕获窗口；
- 控制面 `ControlToolBudgetMs=2000`；
- `tool_task_wait` 单泵等待；`tool_task_output` 默认不阻塞。

### L2 进度心跳

- `ToolTaskProgressSink`：工具进度回调 -> `ToolTaskEntry.ReportProgress`；
- `ToolTaskSnapshot` 新增 `LastProgressAt`、`ProgressMessage`、`LastProgress`；
- `ToolTaskWatchdogPolicyChain` 改为按“距最后进度”判 Suspect/Escalated，不再只看总耗时；
- `QueryEngine.StartHostedExecution` 创建 sink，`InvokeToolAsync` 把进度传给网关/注册表；
- 测试：`ToolTaskHostTests.Start_ProgressSink_UpdatesSnapshotHeartbeat` 通过；`ToolTaskWatchdogSourceTests.Collect_RecentProgress_ResetsStallTimer` 通过。

### L3 已接的可见证据

`ToolTaskWatchdogSource` 当前能收集：

- 工具 `ProgressType` / 最后输出摘要；
- shell 任务 `taskId` -> `ISystemActuatorRegistry.GetTaskAsync`：status、active elapsed、exit code、stderr；
- MCP progress 的 `serverName` / `status`；
- `IAgentNotificationQueue.HasPendingNotifications` 的邮箱 pending 证据；
- Escalated 首次事件通过 `IAgentNotificationQueue.EnqueueNotice` 进入异步邮箱（已验证）。

### L5 现有部分

- `ToolTaskHealthStateMachine`：`Running → Suspect → Diagnosing → Escalated`；
- `ToolTaskWatchdogPolicyChain`：`Escalate → Suspect → Healthy`；
- 事件文本包含：检查进程/锁/邮箱/网络、`tool_task_cancel`、换工具、写入不要静默重试。

### 写入原子性（既有实现，非本轮新增）

- `FileWriter` 已统一走 `AtomicFile.WriteAsync`：租约 + 临时文件 + `MoveFile(overwrite)`；
- 取消时 `WriteAllTextAsync(ct)` 中止，失败分支删除临时文件，目标文件不变。
- **仍需补取消语义的针对性回归测试**，不能只引用代码。

## 3. 未完成

| 项 | 状态 | 说明 |
|---|---|---|
| L3 锁等待证据 | ❌ | 没有全局锁等待图/AtomicFile 租约等待统计 |
| L3 网络重连证据 | ❌ | MCP status 有，但没有 reconnect/重试计数 |
| L3 邮箱深度 | ⚠️ | 只有 `HasPendingNotifications` 布尔，没有队列深度 |
| L4 恢复 | ⚠️ | 已有 `ToolTaskRecoveryAdvisor`：写入升级、只读重试、shell 取消、MCP 换工具；**没有自动执行**，执行权仍归 AI/用户 |
| L5 结构化升级 | ⚠️ | mailbox `HardLimit` 通知已带 `task_id/action`；没有用户确认票据/升级状态机 |
| 看门狗异步邮箱 | ✅ | Escalated 首次事件已接 `IAgentNotificationQueue`，并通过测试 |
| L2 进度心跳 | ✅ | `ToolTaskProgressSink` + Snapshot 最后进度 + 策略链按停滞时长判断 |
| 写入原子取消回归 | ✅ | `AtomicFile` 既有实现 + 新增 `Write_CancelledBeforeCommit_KeepsOriginalAndNoTempFile`：取消后目标不变、临时文件清理通过 |
| 真实长任务 | ❌ | 无有效 LLM 凭据；未跑 1 小时/并行取消/写入取消 |

## 4. 关键代码落点

```
modules/abstractions/hands/tools/interfaces/IToolTaskHost.cs          ToolTaskProgressSink / Snapshot 字段
modules/cognition/hands_core/tool_handlers/core/task_host/ToolTaskHost.cs  ReportProgress / ToSnapshot
modules/cognition/brain_query/query2/token_budget/core/QueryEngine.ToolExecution.cs  StartHostedExecution / InvokeToolAsync
modules/cognition/brain_query/query2/token_budget/perception/sources/ToolTaskWatchdogSource.cs
modules/cognition/brain_query/query2/token_budget/perception/sources/ToolTaskWatchdogPolicyChain.cs
modules/abstractions/hands/tools/interfaces/ToolTaskHealthStateMachine.cs
modules/abstractions/hands/tools/interfaces/ToolCallLifecycle.cs
modules/abstractions/infrastructure/io/services/file_ops/AtomicFile.cs
modules/abstractions/infrastructure/io/services/file_ops/FileWriter.cs
```

## 5. 交接时已验证

- L3 最新 `EnqueueNotice` / evidence 改动：Brain.Query/Hands.Core 编译通过；ToolTaskWatchdog 相关测试 9 通过；L2 心跳测试 1 通过。
- 全仓 `Build-AllDomains -Changed`：239 项目通过，用时 01:51.04。
- `Verify-StyleGate` 0；`Verify-NullForgivingBudget` 生产 0、基线一致。
- `AtomicFileAcceptanceTests.Write_CancelledBeforeCommit_KeepsOriginalAndNoTempFile`：通过。
- `ToolTaskRecoveryAdvisorTests`：5 通过（写入升级/只读重试/shell 取消/MCP 换工具/非升级态检查）。
- `ToolTaskWatchdogSourceTests` / 健康状态机：12 通过（含 mailbox Escalated 通知）。
- 真实 `jcc.exe` 已证明看门狗接线（`[PERCEPTION] tool-task-watchdog wired suspect=300s escalate=3600s`），但真实长任务未触发。

## 6. 下一步顺序

1. **先验证当前 L3**：编译 Brain.Query/Hands.Core，跑 `ToolTaskWatchdogSourceTests`、`ToolTaskHostTests.Start_ProgressSink...`，再全仓编译 + 门禁。
2. **补 L3 锁/网络证据**：提供可选的锁等待探针/网络重连探针接口，不伪造数据；没有探针时明确写 `unknown`。
3. **补原子写入取消回归**：断言取消后目标文件内容不变、临时文件被清理。
4. **L4 恢复**：先做幂等分类（只读/可重试/不可重试），再允许自动重试/重启；写入类默认只升级不自动重试。
5. **L5 升级**：将 watchdog 的 Escalated 事件统一走 `IAgentNotificationQueue`，带 task_id、证据、建议动作；补用户确认状态。
6. **真实长任务**：有凭据后跑 1 小时、并行多任务、取消指定 task_id、写入中途取消。
7. **分支/PR**：确认 `w1` 与 `origin/w1` 差异，按项目规则同步；不要直接 reset 掉未合并 L3。

## 7. 交接命令

```powershell
dotnet build modules/cognition/brain_query/Brain.Query.csproj --no-restore
dotnet build modules/cognition/hands_core/Hands.Core.csproj --no-restore
dotnet test modules/cognition/brain_other_tests/Brain.Other.Tests.csproj --no-build --filter "FullyQualifiedName~ToolTaskWatchdogSourceTests"
dotnet test modules/cognition/hands_tool_handlers_tests/Hands.ToolHandlers.Tests.csproj --no-build --filter "FullyQualifiedName~ToolTaskHostTests.Start_ProgressSink"
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed
python non_deliverables_tools/scripts/Verify-StyleGate.py
python non_deliverables_tools/scripts/Verify-NullForgivingBudget.py
```

真实启动接线（无 LLM 凭据时只证接线）：

```bash
JCC_DEBUGLOG=1 JCC_DTOT=0 artifacts/bin/JoinCode/Debug/net10.0/jcc.exe --trust --no-confirm -p "startup wiring check"
```

期望看到：

```text
[PERCEPTION] tool-task-watchdog wired suspect=300s escalate=3600s
[PERCEPTION] session sources=6
[LOOP-STATE] None->Perceiving op=BeginQuery
```

## 8. 交接红线

- **不要把“事件已发出”说成“自动恢复已完成”**；L4 还没有执行器。
- **不要用单测代替真实长任务**；当前没有凭据，必须如实标注。
- **不要 reset 掉未合并的 L3**；先确认 `w1` / `origin/w1` / `origin/main` 三者关系。
- **写入取消只能算协作式**，除非原子写入回归测试通过。