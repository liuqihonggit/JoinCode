# TASK348 目标参数与生命周期清理

- 状态：completed
- 日期：2026-12-23
- 关联：[ADR 0164](../adr/architecture/0164-round-gate-state-machine.md)

## 目标

1. 明确 `/goal` 的职责只是让 AI 持续执行、评估达成并在达成后主动关闭目标循环。
2. 删除无法真正恢复工作区的 `/goal reset` 及其引擎/注册表/状态机/管道链路，避免“目标归零但代码没回退”的假重置。
3. 删除没有实际约束作用的轮次参数：`GoalState.TurnBudget` 与 DSH `maxGoalRounds` / `NativeGui.DshGoalStore.DefaultMaxGoalRounds`。
4. 保留 `/goal` 主链：启动与 GoalSpec 收集、`goal_get`/`goal_update achieved|unmet`、Goal Graph reviewer 评估、暂停/恢复/清除，以及已有 Token 预算参数。

## 清单

- [x] P1 删除 `/goal reset` 子命令、枚举常量、状态机操作、引擎与注册表 ResetAsync、生命周期中间件分支与相关测试
- [x] P2 删除 `TurnBudget` 字段及 Goal Graph 终止判断、测试
- [x] P3 删除 DSH `maxGoalRounds` 请求/视图/落盘/投影字段及默认轮次上限参数
- [x] P4 清理 `/goal` 状态提示、帮助、slash 命令参考与提示词快照中的 reset 残留
- [x] P5 全仓构建、测试与门禁复核

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 删除 `/goal reset` | GoalCommand / IGoalEngine / IGoalRegistry / GoalStateTransitions / Lifecycle 中间件 | 是 | 是：`GoalCommandTest`、`Clock.Tests`、`Composition.Tests`、`Guard.Config.Tests` 全部通过；`git grep` 仅剩测试中的“不得包含 reset”断言与 `/clear` 别名 |
| 删除 `TurnBudget` | GoalState / GoalEngine / NodeCompletionPipeline / GoalGraph 测试 | 是 | 是：`Clock.Tests` 537 项通过 |
| 删除 DSH `maxGoalRounds` | DshGoalsCreateRequest / DshGoal / DshGoalDocument / DshGoalView / DshGoalStore / DshSessionStore / DshGoalRpcHandlers | 是 | 是：`NativeGui.Core.Tests` 438 项通过，投影 wire 不再包含 maxGoalRounds |
| 参数目录清理 | params-native_gui.yaml / docs/reference/params.md | 是 | 是：`Verify-FeatureFlagCatalog.py`、`Verify-ConstClassification.py`、`Verify-EnvCatalog.py` 通过 |
| 帮助/提示词同步 | help.txt / slash-commands.md / state_machine_design.yml / 提示词快照 | 是 | 是：`Brain.Prompts.Tests` 246 项、`Verify-PromptYamlConsistency.py`、`Verify-SlashCommandPolicies.py` 通过 |

## 验证记录

- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`：退出码 0，240 个项目通过。
- 测试：Composition 1751、Clock 537、Guard.Config 1557、Brain.Prompts 246、Brain.Other 814、NativeGui.Core 438，全部 0 失败。
- 门禁：`Verify-JccaRegulation.py`、`Verify-DocMetadata.py`、`Verify-FeatureFlagCatalog.py`、`Verify-ConstClassification.py`、`Verify-NoLockPrimitives.py`、`Verify-AdrNumbering.py`、`Verify-PromptYamlConsistency.py`、`Verify-SlashCommandPolicies.py`、`Verify-EnvCatalog.py`、`Verify-ToolParamNames.py` 全部退出码 0。