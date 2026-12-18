# TASK308 — 后台任务健康看门狗

- 状态：implemented（2026-12-18）
- 上游：[ADR 0224](../adr/architecture/0224-tool-task-watchdog-and-health-fsm.md)、[ADR 0221](../adr/architecture/0221-all-background-admission-and-bounded-wait-hook.md)

## 1. 范围

| 做 | 不做 | 理由 |
|---|---|---|
| Running/Suspect/Diagnosing/Escalated 健康状态机 | 把健康态塞进 ToolCallLifecycle | 两套状态职责不同 |
| 超阈值产生带 task_id 的证据事件 | 自动杀死所有超时任务 | 先让 AI/用户看证据再决策 |
| 提示进程/锁/邮箱/网络/写入检查 | 自动回滚写入 | 写入需要工具级幂等/原子提交 |
| 按 task_id 精确取消 | 会话级误杀 | 并行任务必须隔离 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ToolTaskHealthStateMachine` | 看门狗源 | ✅ | ✅ 合法/非法迁移 2 条 |
| `ToolTaskWatchdogSource` | `QueryEngine.CreatePerceptionSession` | ✅ | ✅ 未超阈值/Suspect/Escalated/终态 4 条 |
| 阈值开关 | `JCC_TOOL_WATCHDOG` + 感知参数 | ✅ | ✅ 16 开关目录测试 |
| 证据事件标记 | `PerceptionSession` 压缩探针 | ✅ | ✅ 感知标记测试 |

## 3. 改动文件

```
modules/abstractions/hands/tools/interfaces/ToolTaskHealthStateMachine.cs
modules/cognition/brain_query/query2/token_budget/perception/sources/ToolTaskWatchdogPolicyChain.cs
modules/cognition/brain_query/query2/token_budget/perception/sources/ToolTaskWatchdogSource.cs
modules/cognition/brain_query/query2/token_budget/core/QueryEngine.cs
modules/cognition/brain_other_tests/query/perception/ToolTaskHealthStateMachineTests.cs
modules/cognition/brain_other_tests/query/perception/ToolTaskWatchdogSourceTests.cs
modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs
resources/config/feature_flags/flags.yaml
resources/config/feature_flags/params-cognition.yaml
```

## 4. 验收记录

- `Build-AllDomains.ps1 -Changed`：239 个项目通过，用时 00:15.40。
- `ToolTaskHealthStateMachineTests` / `ToolTaskWatchdogSourceTests`：6 通过。
- `Brain.Other.Tests`：721 通过（含看门狗与长任务自检）。
- `FeatureFlagCatalogParametersTests`：16 开关通过。
- **真机启动接线**：`JCC_DEBUGLOG=1 JCC_DTOT=0 jcc.exe --trust --no-confirm -p "startup wiring check"` 真实进程输出：
  - `[PERCEPTION] tool-task-watchdog wired suspect=300s escalate=3600s`
  - `[PERCEPTION] session sources=6 backgroundAlreadyInjected=False`
  - `[LOOP-STATE] None->Perceiving op=BeginQuery`
  随后 LLM 因 DeepSeek 401 失败；这不影响“看门狗源已接入真实进程”的结论，但真实长任务证据链仍未验证。