# TASK309 — 工具执行卡死治理交接

- 状态：landed（2026-12-19 续作落地；仅「真实长任务」受限于无 LLM 凭据未验证）
- 上游：ADR 0221（全后台）、ADR 0224（健康看门狗）、ADR 0220（调用生命周期）、ADR 0225（证据探针 / 只读受限自动恢复 / 升级票据）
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
| L3 锁等待证据 | ✅ | `ILockWaitProbe` + `FileLockWaitProbe`：`InProcessLeaseRegistry.ClaimAsync` 首次占位失败、`CrossProcessLock.AcquireAsync` 首次租约创建失败都计入 waits/timeouts/max/active；未装配写 `lock=unknown` |
| L3 网络重连证据 | ✅ | `INetworkReconnectProbe` + `McpReconnectProbe`：`RemoteClientManager.ReconnectWithBackoffAsync` 记录 attempts/success/failures/giveups/active；未装配写 `network=unknown` |
| L3 邮箱深度 | ✅ | `IAgentNotificationQueue.PendingCount`（跨桶总条数）；证据写 `agent-mailbox=pending depth=N` / `empty depth=0` / `unknown` |
| L4 恢复 | ✅ | `ToolTaskRecoveryAdvisor.Classify` 三档（ReadOnly/Retryable/NonRetryable）+ `ToolTaskRecoveryExecutor` + `IToolTaskHost.TryRestart`：只读且升级态且尝试未满（默认 2 次，含首次）才取消并重启一次；写入/未知/外部组只升级不自动重试；开关 `JCC_WATCHDOG_AUTO_RECOVERY` |
| L5 结构化升级 | ✅ | `ToolTaskEscalationStateMachine`（None→AwaitingConfirmation→Confirmed→Closed）；Escalated 首次开票据 `escalation:{taskId}`，邮箱通知带 `task_id`/`ticket`/`action`/`allowed`+完整证据；任务终态自动确认关单，`TryConfirmTicket` 供显式确认 |
| 看门狗异步邮箱 | ✅ | Escalated 首次事件已接 `IAgentNotificationQueue`，并通过测试 |
| L2 进度心跳 | ✅ | `ToolTaskProgressSink` + Snapshot 最后进度 + 策略链按停滞时长判断 |
| 写入原子取消回归 | ✅ | `AtomicFile` 既有实现 + 新增 `Write_CancelledBeforeCommit_KeepsOriginalAndNoTempFile`：取消后目标不变、临时文件清理通过 |
| 真实长任务 | ❌ | 无有效 LLM 凭据；未跑 1 小时/并行取消/写入取消（如实保留未验证） |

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

## 9. 2026-12-19 续作落地与验收

### 9.1 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ToolTaskEvidenceProbes`（`ILockWaitProbe` / `INetworkReconnectProbe` + 证据记录） | `ToolTaskWatchdogSource.Collect` 三段证据（mailbox / lock / network） | ✅ | ✅ 单测 `Collect_LockAndNetworkProbes_IncludeEvidence`；真机启动 `lockProbe=True networkProbe=True recovery=True` |
| `FileLockWaitProbe` + `InProcessLeaseRegistry.ClaimAsync` / `CrossProcessLock.AcquireAsync` 等待统计 | `misc_infrastructure.yaml` 注册 `service/ILockWaitProbe` | ✅ | ✅ `FileLockWaitProbeTests` 1 通过；真实跨进程争用未单独压测 |
| `McpReconnectProbe` + `RemoteClientManager.ReconnectWithBackoffAsync` 重连计数 | `mcp.yaml` 注册 `service/INetworkReconnectProbe` | ✅ | ⚠️ DI 接线已验（`networkProbe=True`）；真实断线重连计数路径未触发（无网络故障场景） |
| `IAgentNotificationQueue.PendingCount`（跨桶深度） | `ToolTaskWatchdogSource.DescribeMailbox`（`pending depth=N` / `empty depth=0` / `unknown`） | ✅ | ✅ `Collect_ShellAndMailboxEvidence_IncludesAgentMailboxPending` 断言 `depth=3` |
| `ToolTaskRecoveryAdvisor.Classify` 三档 + `ToolTaskRecoveryExecutor` + `IToolTaskHost.TryRestart` | `QueryEngine.BuildWatchdogRecovery`（开关 `JCC_WATCHDOG_AUTO_RECOVERY`，上限 `WatchdogRecoveryMaxAttempts=2`） | ✅ | ✅ 单测：只读升级自动重启、写入升级永不重启、终态/未知返回 null；真机 `recovery=True`；真实长任务 ❌ |
| `ToolTaskEscalationStateMachine`（None→AwaitingConfirmation→Confirmed→Closed）+ 通知 XML `ticket/action/allowed` | `ToolTaskWatchdogSource.OnEscalated` / `TryConfirmTicket` / `TryGetTicket` / 终态 `CloseEscalation` | ✅ | ✅ `Collect_EscalatedTask_RaisesTicketWithConfirmAndClose`、`EscalationStateMachine_FollowsRaiseConfirmClose`；真实运行未触发 Escalated ❌ |
| 开关 `ToolWatchdogAutoRecovery` + 参数 `PerceptionSession.WatchdogRecoveryMaxAttempts` | `flags.yaml` / `params-cognition.yaml` | ✅ | ✅ `Verify-FeatureFlagCatalog.py`（17 开关 / 6 阈值 / 1132 参数） |
| 真实长任务（1 小时、并行取消、写入中途取消、外部组） | — | — | ❌ 未验证：环境 `DEEPSEEK_API_KEY` 被上游 401 拒绝，仅能验证启动接线 |

### 9.2 本次真实命令与输出（原样摘要）

```text
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed
[全仓] 改动命中契约面/资源生成输入 5 个文件 — 自动升级全仓编译。
[build] 通过：239 个项目，用时 00:19.32
（日志末尾：0 个警告 / 0 个错误 / 已用时间 00:00:19.04）

dotnet test Brain.Other.Tests --filter ToolTaskWatchdogSourceTests|ToolTaskRecoveryAdvisorTests → 通过 20，失败 0
dotnet test Hands.ToolHandlers.Tests --filter ToolTaskHostTests|ToolTaskToolHandlersTests → 通过 21，失败 0
dotnet test Infra.Utils.Tests --filter FileLockWaitProbeTests → 通过 1，失败 0

python non_deliverables_tools/scripts/Verify-ServiceClassification.py --write
[OK] typed=1062 entries=1062 serviceCount=911 baseline=1062（已写入基线）
python non_deliverables_tools/scripts/Verify-PartCatalog.py
[OK] 零件目录一致: nodes=260 services=911 consumers=120 ...
python non_deliverables_tools/scripts/Verify-AdrNumbering.py
[OK] ADR 编号门禁通过：220 个 ADR，历史重号 12 组（冻结基线 12 组）
python non_deliverables_tools/scripts/Verify-TaskNumbering.py
[OK] 任务编号门禁通过：302 份任务文档，TASK152+ 编号唯一且标题一致
python non_deliverables_tools/scripts/Verify-FeatureFlagCatalog.py
[OK] 开关目录通过：17 开关 / 6 阈值 / 1132 参数 / 97 TUI 参数（分域 16 文件）
Verify-StyleGate / Verify-NullForgivingBudget / Verify-LineEndings → 全部 exit 0
```

真机启动接线（`JCC_DEBUGLOG=1 JCC_DTOT=0 jcc.exe --trust --no-confirm -p "startup wiring check"`）：

```text
[LOOP-STATE] None->Perceiving op=BeginQuery
[PERCEPTION] tool-task-watchdog wired suspect=300s escalate=3600s lockProbe=True networkProbe=True recovery=True
[PERCEPTION] session sources=6 backgroundAlreadyInjected=False
[LOOP-STATE] Perceiving->Reasoning op=PerceptionCompleted
错误: HTTP 401: 供应商 'deepseek' 的 API Key 被上游拒绝 ... （该 Key 来自环境变量 DEEPSEEK_API_KEY）
[LOOP-STATE] Reasoning->Failed op=Fail
```

### 9.3 未验证路径及原因

- 真实长任务 / 真实 Escalated 事件 / 自动重启后的续跑观察：环境无有效 LLM 凭据（401），未进入工具执行。
- MCP 真实断线重连计数：无网络故障注入场景，仅证明探针已装配。
- 外部组（非读非写但有副作用）恢复决策：按分类默认 `NonRetryable` 只升级不自动重试，有单测兜底（`Collect_EscalatedWriteTask_NeverAutoRestarts` 覆盖写入档），外部组无专门样本。

关联决策：[ADR 0225](../adr/architecture/0225-tool-task-watchdog-evidence-probes-recovery-and-escalation-ticket.md)（并修订 [ADR 0224](../adr/architecture/0224-tool-task-watchdog-and-health-fsm.md)「不自动杀任务」一句）。

## 10. 2026-12-19 真机 5 秒看门狗模拟与逐项打勾

### 10.1 用户三点验收清单（逐个打勾）

- [x] **1. 真机实际跑一遍看门狗**：`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe` 连接本机 `OpenAI.MockServer`，真实执行 `bash sleep 4`，完整触发 Suspect → Escalated → 升级票据 → 异步邮箱 HardLimit → 轮次结束关单；探针 13 项断言全部通过（exit=0，run 耗时 7.31s，其中模拟对话约 5s）。
- [x] **2. 约 5 秒模拟测试 + 可调参数**：复用既有参数 `JCC_PARAM_SESSION_TOOL_MAP_DURATION_MS=200`、`JCC_PARAM_PERCEPTION_SESSION_WATCHDOG_SUSPECT_MS=1500`、`JCC_PARAM_PERCEPTION_SESSION_WATCHDOG_ESCALATE_MS=3000`（`params-cognition.yaml` 已有 `WatchdogSuspectMs` / `WatchdogEscalateMs` / `WatchdogRecoveryMaxAttempts`），未新增参数；模拟脚本已固化为 `non_deliverables_tools/scripts/task309_watchdog_sim_probe.py`，一条命令可重复跑。
- [x] **3. 逐项打勾后才 PR**：本节四列验收表 / 清单已逐项核对；未验证项如实标 ❌，随后再提交并创建 PR。

### 10.2 可重复的 5 秒模拟探针

```powershell
python non_deliverables_tools\scripts\task309_watchdog_sim_probe.py
```

- 探针自建临时 MockServer 配置（随机端口、5 个 scripted turn：turn0 `bash sleep 4`，turn1~3 各 `delay_ms=1500` 调 `read README.md`，turn4 收尾），写 `.xxx/watchdog-sim-probe/appdata/`，运行真实 `jcc.exe --trust --no-confirm -p "看门狗 5 秒模拟测试"`。
- 关键环境变量：`JCC_PARAM_SESSION_TOOL_MAP_DURATION_MS=200`（`IActiveRuntimeClock` 由 `SessionToolMap.StartMonitoring` 的 tick 推进，周期必须同步缩短）、`JCC_PARAM_PERCEPTION_SESSION_WATCHDOG_SUSPECT_MS=1500`、`JCC_PARAM_PERCEPTION_SESSION_WATCHDOG_ESCALATE_MS=3000`、`JCC_DEBUGLOG=1`、`JCC_DTOT=0`。
- 断言覆盖：monitoring started、wired 探针/恢复接线、Suspect+Escalated 两次注入、`escalated action=Cancel`、票据 id 匹配、邮箱 `HardLimit` 入队、轮次结束 `status=Completed confirmed=completed state=Closed`，以及 MockServer dump 中真实注入文本含 `健康态 Diagnosing` / `Escalated`、三段探针证据与升级票据通知。

真机原始关键输出（`.xxx/watchdog-sim-probe/run.log`）：

```text
[SESSION-TOOLMAP] monitoring started (active runtime clock advancing)
[PERCEPTION] tool-task-watchdog wired suspect=2s escalate=3s lockProbe=True networkProbe=True recovery=True
[PERCEPTION] inject len=66 handles=1 events=0
[PERCEPTION] inject len=359 handles=3 events=1
[WATCHDOG] escalated task=tooltask-ccb20043fcda ticket=escalation:tooltask-ccb20043fcda action=Cancel elapsed=3s recovery=-
[PERCEPTION] inject len=334 handles=2 events=1
[WATCHDOG] escalation closed task=tooltask-ccb20043fcda status=Completed confirmed=completed state=Closed
```

探针自身输出：

```text
[PASS] jcc exit code 0
[PASS] SessionToolMap monitoring started
[PASS] watchdog wired flags
[PASS] suspect + escalated injected (>=2 events)
[PASS] watchdog escalated action=Cancel
[PASS] escalation ticket id matches task
[PASS] HardLimit notification enqueued
[PASS] escalation ticket closed on turn end
[PASS] mock dump contains Diagnosing observation
[PASS] mock dump contains Escalated prompt
[PASS] mock dump contains probe evidence
[PASS] mock dump contains escalation ticket notice
[INFO] elapsed=7.31s new_dumps=5
[DONE] watchdog 5s simulation passed (13 checks)
```

### 10.3 真机模拟拦到的三个缺陷与修复

| 缺陷（真机现象） | 根因 | 修复 |
|---|---|---|
| 看门狗完全不动，`Elapsed` 恒 0s | 全仓无人调用 `IHost.StartAsync()`，`SessionToolMapMonitoringHostedService` 从未启动，`ActiveRuntimeClock.Active` 不推进 | `EngineSessionFactory.InitializeRuntimeServicesAsync`（`!options.Skip.ChatServices`）新增 `StartSessionToolMapMonitoringAsync`：启动托管服务并打 `[SESSION-TOOLMAP] monitoring started` 诊断 |
| Suspect 后永远不升级 Escalated | Suspect 与 Escalated 复用同一 `EventId/Marker=watchdog:{taskId}`，`PerceptionSession.ShouldRenderEvent` 对已渲染 MustNotify 要等 `ReNotifyInterval`，升级事件被当重复压制 | `ToolTaskWatchdogSource` 升级态改用独立 `watchdog-escalated:{taskId}`（EventId/Marker 一致），并补 `[WATCHDOG] escalated ...` 诊断 |
| shell 任务永不升级 | 策略链用墙钟 `LastProgressAt` 判停滞，`ShellExecutionMiddleware` 每秒发 `bash_progress` 心跳把停滞时长刷成 0 | `ToolTaskWatchdogPolicyChain` 改为纯活跃时长 `snapshot.Elapsed >= 阈值`（与墙钟和进度心跳解耦）；新增/更新单测 `Collect_RecentProgress_DoesNotResetActiveElapsedThreshold`、`Collect_SuspectThenEscalate_UsesDistinctEventIds` |

### 10.4 四列验收表（本轮更新）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `EngineSessionFactory.StartSessionToolMapMonitoringAsync`（托管监控启动） | `SessionToolMapMonitoringHostedService` → `SessionToolMap.StartMonitoring` → `ActiveRuntimeClock.Advance` | ✅ | ✅ 真机 `[SESSION-TOOLMAP] monitoring started`，5 秒模拟 `ToolTaskHost` Elapsed 推进至 3s |
| `ToolTaskWatchdogPolicyChain` 活跃时长口径 | `ToolTaskWatchdogSource.CollectAsync` | ✅ | ✅ 单测 21 通过；真机 `elapsed=3s` 触发升级 |
| 升级态独立 EventId | `PerceptionSession.ShouldRenderEvent` / 注入 | ✅ | ✅ 真机两次 `[PERCEPTION] inject ... events=1`；单测 `Collect_SuspectThenEscalate_UsesDistinctEventIds` |
| 看门狗升级 → 票据 → 邮箱 → 终态关单 | `ToolTaskEscalationStateMachine` / `IAgentNotificationQueue` | ✅ | ✅ 真机 `escalated`、`enqueue ... kind=HardLimit`、`escalation closed ... state=Closed` |
| 可重复 5 秒模拟探针 | `non_deliverables_tools/scripts/task309_watchdog_sim_probe.py` | ✅ | ✅ 本次实跑 13 项断言全过（7.31s） |
| L4 只读自动恢复 | `ToolTaskRecoveryExecutor` + `IToolTaskHost.TryRestart` | ✅ | ⚠️ 单测 `Collect_EscalatedReadOnlyTask_AutoRestartsWithExecutor` + 真机接线 `recovery=True`；真机只读卡死样本 ❌（命名管道 `\\.\pipe\...` 被读工具 UNC 防护拒绝，Windows 文件系统 symlink 需管理员权限，未构造出真实只读阻塞路径） |
| 真实 1 小时长任务 | — | — | ❌ 未跑满 1 小时；用可调阈值 5 秒模拟覆盖同一条看门狗链路 |
| 全仓编译 / 门禁 / 单测 | — | — | ✅ `Build-AllDomains.ps1 -Changed` 通过 3 项目 0 警告；`ToolTaskWatchdogSourceTests|ToolTaskRecoveryAdvisorTests` 21 通过 0 失败；9 项门禁全 exit 0 |

### 10.5 本轮未验证路径及原因

- **L4 只读自动恢复真机触发**：`read` 工具拒绝 UNC 命名管道路径；Windows 符号链接需管理员权限；未找到无需提权即可造成只读工具真实阻塞的本地路径，故仅单测 + 真机 DI 接线（`recovery=True`）验证。
- **真实 1 小时任务**：阈值参数（`WatchdogSuspectMs` / `WatchdogEscalateMs`）已可经 `JCC_PARAM_*` 调小，5 秒模拟验证了同一状态机与策略链；未做真实 1 小时挂机。