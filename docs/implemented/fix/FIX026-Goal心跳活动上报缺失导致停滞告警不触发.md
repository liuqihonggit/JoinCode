# FIX026. Goal 心跳活动上报缺失导致停滞告警不触发

- 状态：completed
- 日期：2027-01-02
- 关联：`GoalEngine.Runtime.cs`、`GoalEngineTests.cs`、TASK413

## 现象

TASK413 验收时排查 Goal 停滞告警链路发现：`IGoalHeartbeat.StartActivityAsync` / `StopActivityAsync` 在整个 `modules` 生产代码中没有调用方，只有 `GoalHeartbeatTests` 调用。`GoalHeartbeat` 的周期定时器只在 `RefCount > 0` 时启动，因此运行中的 Goal 永远不会触达 `GoalEngine.OnHeartbeatAsync`，`CheckStagnationAndAlert` 不会执行，`goal_stagnation_alert` 槽位在真实进程中不会注入。

## 根因

`GoalEngine.RunGoalLoopAsync` 只在构造时注册了 `OnHeartbeatAsync` 回调，并在暂停/清除路径调用 `ResetAsync`，但每轮 `RunSingleGoalRoundAsync` 的执行从未上报会话活动。`GoalHeartbeat.RefCount` 恒为 0，`StartActivity` 中的 `_timers.StartPeriodicTimer` 分支不会进入。

## 修复

- `GoalEngine.Runtime.cs`：`RunGoalLoopAsync` 每轮调用 `RunSingleGoalRoundAsync` 前后包一对 `StartActivityAsync(SessionActivityReason.TaskProcessing)` / `StopActivityAsync(SessionActivityReason.TaskProcessing)`，用 `try/finally` 保证轮次异常或被取消时也配对停止。
- `GoalEngineTests.cs` 新增两项回归测试：
  - `GoalLoop_Should_Report_Heartbeat_Activity_Around_Round`：断言一轮目标执行会 Start/Stop 心跳活动。
  - `GoalStagnationAlert_WhenHeartbeatFires_Should_BeInjected_Into_Next_Round_Prompt`：用 mock `IGoalStateStore` 回放 5 分钟前创建的 Paused 目标，捕获心跳回调并手动触发，断言下一轮 `AgentSpawnOptions.Prompt` 同时包含 `STAGNATION ALERT` 与共享片段「二分」。

## 验收（真实输出）

- 定向单测：

```
$ dotnet test modules\storage\clock_tests\Clock.Tests.csproj --filter "FullyQualifiedName~GoalEngineTests" --nologo -v:minimal
已通过! - 失败:     0，通过:    21，已跳过:     0，总计:    21，持续时间: 588 ms - JoinCode.Clock.Tests.dll (net10.0)

$ dotnet test modules\storage\clock_tests\Clock.Tests.csproj --filter "FullyQualifiedName~GoalHeartbeat" --nologo -v:minimal
已通过! - 失败:     0，通过:    21，已跳过:     0，总计:    21，持续时间: 393 ms - JoinCode.Clock.Tests.dll (net10.0)
```

- 构建：`dotnet build modules\apps\cli\JoinCode.csproj --nologo -v:minimal` → `0 个警告 / 0 个错误`。
- 无真实 LLM 的真机端到端（mock LLM + Windows Terminal TUI）：

```
环境：JCC_ENDPOINT=http://127.0.0.1:18878、JCC_VENDOR=deepseek、JCC_MODEL_ID=deepseek-chat、
      JCC_SKIP_MODEL_FETCH=1、JCC_DTOT=0、独立 JCC_APP_DATA_FOLDER、
      JCC_PARAM_GOAL_ENGINE_RUNTIME_STAGNATION_ELAPSED_THRESHOLD_SECONDS=2、
      JCC_PARAM_GOAL_HEARTBEAT_DURATION_MS=500、MOCK_SLOW=2.2
操作：真机 TUI 输入 /goal test goal（界面显示「/goal 已启动 … 状态：运行中」）
mock-requests.jsonl：7 条 /chat/completions 请求，req#6、req#7 的 user 消息命中停滞告警槽位：
  STAGNATION ALERT: This goal has been running for 2s with only 0 turn(s) completed (avg 2s/turn).
  ...
  当你觉得任务难以完成时，试试用步骤化形式重新梳理好问题，列出 1、2、3、4……并记录到笔记；制造火箭并不是一蹴而就的，而是每次把问题二分，先做到你能完成的部分。
goal-state 落盘：turnsCompleted=1，stagnationAlertedAt=2027-01-01T17:57:56.0538793Z
```

告警文本长度 1433 字符，`hasAlert=True`、`hasBisection=True`，证明「Goal 回合活动 → GoalHeartbeat 定时器 → 停滞检查 → 槽位装配 → 下一轮请求体」在真机进程内全链路成立。

## 未验证路径

- 真实 LLM 的评估结果与真实小时级等待：模型判断本身不依赖本修复；本轮 mock 评估器返回格式异常使目标不会达成，只验证停滞告警注入链路。
- TUI 辅助驱动 `tui_driver.py launch-wt` 在 Windows Terminal（ConPTY）下 `AttachConsole` 失败，本次键鼠注入改用 `wt_driver.py` 完成，未修改该验收辅助脚本。
