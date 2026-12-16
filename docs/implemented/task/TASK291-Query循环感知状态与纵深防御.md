# TASK291 ReAct 循环感知状态与纵深防御

- 状态：已完成（2026-12-16）
- 关联：[ADR 0216](../adr/architecture/0216-react-loop-perception-state.md)
- 用户输入：ReAct 循环是否状态机；加入“感知”状态表示后台/远程/钩子等；不造成超时、防止死后台，并有生命周期追踪/间隔提示/必然提示等纵深防御

## 1. 任务清单

| # | 任务 | 落点 | 状态 |
|---|---|---|---|
| 1 | 循环状态机（Phase/Operation/Transit 语义操作表） | `Brain.Query/query2/token_budget/core/QueryLoopStateMachine.cs` | ✅ |
| 2 | 感知契约（Source/Handle/Event/Snapshot） | `Abstractions.Primitives.Interfaces/src/perception/` | ✅ |
| 3 | 感知会话（有界收集/分级渲染/必达去重/间隔记账） | `Brain.Query/.../perception/core/PerceptionSession.cs` | ✅ |
| 4 | 四个感知源（后台/钩子/系统/待确认） | `Brain.Query/.../perception/sources/` | ✅ |
| 5 | 后台结构化快照 + 死进程对账 | `IBackgroundStatusDigest` + `BackgroundStatusDigestProvider` + `SessionToolMap` | ✅ |
| 6 | QueryEngine 主循环接线（Perceiving → Finalizing 回灌） | `QueryEngine.cs` | ✅ |
| 7 | 临时投影不落库 | `ChatMessagePersister` + `SessionController.Processing` | ✅ |
| 8 | 开关与参数目录 | `flags.yaml` + `params-cognition.yaml` + `JccFeatureFlags` | ✅ |
| 9 | 单测 | `Brain.Other.Tests/query/perception/` | ✅ 11/11 |
| 10 | 真机验收 | `jcc.exe` 真实查询 + 诊断日志 + transcript | ✅ 见 §3/§4 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `QueryLoopStateMachine` + 12 个语义操作 | `QueryEngine.ExecuteCoreLoopCoreAsync` 每次迁移 | ✅ | ✅ 真机 `[LOOP-STATE]` 全链路（含 Acting/Observing 回边） |
| `IPerceptionSource` + `PerceptionSession` 预算/超时/降级 | `InjectPerceptionAsync` / `CollectMustDeliverAsync` | ✅ | ✅ 真机 `[PERCEPTION] session sources=4`；空内容零注入 |
| `BackgroundPerceptionSource` + `CollectPerceptionAsync` + `ReapDeadProcesses` | 后台句柄投影、死进程必达 | ✅ | 🟡 真机源可用；后台句柄/死进程分支由单测覆盖（无可自然触发的后台任务） |
| `HookPerceptionSource` / `SystemPerceptionSource` / `PendingConfirmationPerceptionSource` | 钩子失败、睡眠恢复、待确认票据 | ✅ | 🟡 真机源可用；`-p` 路径不执行用户钩子（见 §5），失败映射由 `HookPerceptionSourceTests` 覆盖 |
| `<perception>` 不落库 | `ChatMessagePersister.PersistDeltaAsync` / `SessionController.PersistTurnDeltaAsync` | ✅ | ✅ 真机 transcript 无 `<perception>`；`ChatMessagePersisterTests` 5/5 |
| `JCC_PERCEPTION` + 8 个参数 | `JccFeatureFlags` / 参数目录 | ✅ | ✅ 真机 `[PERCEPTION] disabled by JCC_PERCEPTION`；`Verify-FeatureFlagCatalog` 11 开关 / 1126 参数 |

## 3. 验证记录

- `dotnet build modules/cognition/brain_query/Brain.Query.csproj`：0 警告 0 错误
- `dotnet build modules/cognition/brain_context_services/Brain.ContextServices.csproj`：0 警告 0 错误
- `dotnet build modules/apps/engine/JoinCode.Engine.csproj`：0 警告 0 错误
- `dotnet build modules/composition/composition/Composition.csproj`：0 警告 0 错误
- `dotnet build modules/apps/cli/JoinCode.csproj`（真机 `jcc.exe`）：0 警告 0 错误
- `Brain.Other.Tests` 过滤 `QueryLoopStateMachineTests|PerceptionSessionTests|HookPerceptionSourceTests`：11/11 通过
- `Brain.Context.Tests` 过滤 `ChatMessagePersisterTests`：5/5 通过

## 4. 真机验收（真实 `jcc.exe` + 本地 MockServer）

真机输出原样摘录（完整日志 `.xxx/task289/run_*.txt`）：

```text
# 1) 状态机全链路（含工具分支回边）
[LOOP-STATE] None->Perceiving op=BeginQuery
[LOOP-STATE] Perceiving->Reasoning op=PerceptionCompleted
[LOOP-STATE] Reasoning->Acting op=ResponseWithToolCalls
[LOOP-STATE] Acting->Observing op=ToolsCompleted
[LOOP-STATE] Observing->Perceiving op=ObservationCompleted
[LOOP-STATE] Perceiving->Reasoning op=PerceptionCompleted
[LOOP-STATE] Reasoning->Finalizing op=ResponseWithoutToolCalls
[LOOP-STATE] Finalizing->Completed op=Complete
[RUN] pipeline done, exitCode=0

# 2) 感知会话创建（4 源）+ 空内容零注入
[LOOP-STATE] None->Perceiving op=BeginQuery
[PERCEPTION] session sources=4 backgroundAlreadyInjected=False
[LOOP-STATE] Perceiving->Reasoning op=PerceptionCompleted
[RUN] pipeline done, exitCode=0

# 3) 开关关闭回退
[LOOP-STATE] None->Perceiving op=BeginQuery
[PERCEPTION] disabled by JCC_PERCEPTION
[LOOP-STATE] Perceiving->Reasoning op=PerceptionCompleted
[RUN] pipeline done, exitCode=0
```

| # | 场景 | 结果 |
|---|---|---|
| 1 | 状态机可观察 | ✅ `[LOOP-STATE]` 覆盖 Perceiving/Reasoning/Acting/Observing/Finalizing/Completed |
| 2 | 感知会话 | ✅ `sources=4`；无内容时零注入；transcript 无 `<perception>` |
| 3 | 关闭回退 | ✅ `JCC_PERCEPTION=0` → `[PERCEPTION] disabled by JCC_PERCEPTION`，查询正常完成 |
| 4 | 温度/参数目录 | ✅ `Verify-FeatureFlagCatalog` 11 开关 / 1126 参数 |

## 5. 未在真机触发的分支（如实记录）

- `<perception>` 实际注入文本：`-p` 路径下 UserPromptSubmit/PreToolUse 用户钩子未执行（属既有 CLI 路径限制），故钩子失败必达分支未在真机出现；该分支由 `PerceptionSessionTests.Consume_MustDeliverEvent_RendersOncePerEventId` 与 `HookPerceptionSourceTests` 覆盖。
- 后台句柄间隔提示 / 死进程必达：需要长跑后台任务或真实死进程；本轮无自然触发条件，由 `PerceptionNoticeLedger` 与 `SessionToolMap.ReapDeadProcesses` 的编译/单测路径覆盖，后续 TUI 长任务走查补真机证据。
- 睡眠恢复必达：需要真实系统睡眠，未在本轮执行。