# TASK347 Goal 直接轮询闭环重构

- 状态：completed
- 日期：2026-12-23
- 关联：[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)

## 目标

1. 将 Goal 主链收敛为单实例 `GoalEngine`：`/goal <目标>` 直接启动，不再经 GoalSpec 收集。
2. 每轮执行前动态注入目标、验证方式、硬约束、轮次/Token、上一轮评估反馈与防偏移规则；由独立 `IGoalEvaluator` 判定，未达成继续、达成自动完成并关闭目标开关。
3. 不设固定轮次上限，不提供 `/goal reset` 与工作区快照，保留轮次闸门与 Token 预算。
4. 引入可回退开关 `GoalLoop` / `GoalDirectLoop`，并按 JCC-A 条例完成关→开二值真机验收；旧 Goal Graph 代码暂留作回退路径（P5 归档另行确认范围）。

## 清单

- [x] P1 单实例真相源：`GoalCommand` 优先使用 `IGoalEngine`，`IGoalRegistry` 仅作旧路径回退
- [x] P2 直接启动与 Verification：`GoalState.Verification`、`IGoalEngine.StartAsync` 可选参数、`--verify` 解析与展示
- [x] P3 直接闭环：`RunGoalLoopAsync` 逐轮构造并注入 `<goal-context>`，调用 Evaluator，达成后 `MarkCompletedAsync`
- [x] P3 生命周期：预算耗尽置 `BudgetLimited`；异常终止诚实置 `Unmet`；Pause/Resume 正确取消并重建循环
- [x] P4 测试与文档同步：`GoalEngineLoopTests`、`GoalCommandTest`、帮助/slash 策略/提示词/开关目录
- [x] P4 二值真机验收：`GoalDirectLoop=1` 走直接轮询并两轮达成；`GoalDirectLoop=0` 回退旧 Graph 路径
- [ ] P5 旧 Goal Graph 归档/移除（待确认范围，默认开关已停用）

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 单实例 `GoalEngine` 优先 + 直接启动 | `GoalCommand` / `IGoalEngine` / `GoalToolHandlers` | 是 | 是：`GoalCommandTest`、`Clock.Tests` Goal 过滤 434 项通过；TUI `/goal goal-verify-test --verify verify-test --budget 100000` 输出目标/验证/ID/运行中 |
| 每轮动态注入与独立评估闭环 | `ContinuationPromptBuilder.BuildRoundPrompt` / `GoalEngine.Runtime.RunGoalLoopAsync` / `IGoalEvaluator` | 是 | 是：`GoalEngineLoopTests` 4 项通过；真机 ON 发出 2 次 direct-round + 2 次 evaluator，第 1 轮反馈未达成、第 2 轮含“缺少验证证据”，`/goal status` 显示已完成、轮数 2、评估器 验证通过 |
| 预算/异常/暂停恢复 | `MarkBudgetLimitedAsync` / `FailGoalLoopAsync` / `Pause`/`Resume` | 是 | 是：`GoalLoop_BudgetExhausted_StopsAsBudgetLimited`、`GoalLoop_AgentFailure_ClosesHonestlyAsUnmet`、`GoalLoop_PauseCancelsInFlightRound_ResumeStartsFreshLoop` 通过 |
| 功能开关与旧 Graph 回退 | `JccFeatureFlag.GoalLoop` / `GoalDirectLoop` / `RunLegacyGraphGoalLoopAsync` | 是 | 是：ON 走直接轮询；子开关 OFF（`JCC_GOAL_DIRECT_LOOP=0`）与总开关 OFF（`JCC_GOAL_LOOP=0`）均走旧 Graph 路径（context=False、evaluator=False），见下方二值记录 |
| 帮助与目录同步 | `help.txt` / `slash.yaml` / `slash-commands.md` / `continuation.yml` / `flags.yaml` / `tool_catalog.yaml` | 是 | 是：`Verify-SlashCommandPolicies.py`、`Verify-PromptYamlConsistency.py`、`Verify-FeatureFlagCatalog.py` 通过 |

## 二值真机验收记录（2026-12-23）

- 环境：本地 Windows，`jcc.exe`（`build/build.ps1 -Fast -SkipTests` 产物），临时 mock LLM `http://127.0.0.1:18420`，TUI 经 Windows Terminal 启动，工作目录 `.xxx/acceptance/work-on` 与 `.xxx/acceptance/work-off`。
- 输入（ON）：`/goal goal-verify-test --verify verify-test --budget 100000`
  - `JCC_GOAL_LOOP=1`、`JCC_GOAL_DIRECT_LOOP=1`
  - mock 请求序列：`direct-round(round=1)` → `evaluator(eval=1)` → `direct-round(round=2)` → `evaluator(eval=2)`
  - 校验：`ROUND1 context=True feedback=False obj=True verify=True`；`EVAL1 verification=True objective=True`；`ROUND2 context=True feedback=True obj=True verify=True`；`EVAL2 verification=True objective=True`
  - `/goal status`：状态 已完成、轮数 2、评估器 验证通过
  - 截图：`.xxx/acceptance/wt-on-start.png`、`.xxx/acceptance/wt-on-after.png`、`.xxx/acceptance/wt-on-status.png`
- 输入（OFF 子开关）：同一命令，`JCC_GOAL_LOOP=1`、`JCC_GOAL_DIRECT_LOOP=0`
  - mock 请求序列：`legacy-other ×2`，无 `direct-round`、无 `evaluator`
  - 校验：`kind=legacy-other context=False evaluator=False objective=True`（首条）
  - 截图：`.xxx/acceptance/wt-off-after.png`
- 输入（OFF 总开关）：同一命令，`JCC_GOAL_LOOP=0`、`JCC_GOAL_DIRECT_LOOP=1`
  - mock 请求序列：`legacy-other ×2`，无 `direct-round`、无 `evaluator`
  - 校验：两条均为 `context=False evaluator=False`
  - 截图：`.xxx/acceptance/wt-off-total.png`
- 差异：ON 走新直接轮询（注入 `<goal-context>`、独立评估、两轮自动完成）；子开关 OFF 或总开关 OFF 均走旧 Graph 回退路径，不注入 `<goal-context>`、不调用独立评估器。

## 验证记录

- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`：退出码 0，240 个项目通过（`[build] 通过：240 个项目，用时 00:20.85`）。
- 测试：
  - `dotnet test Clock.Tests --filter "FullyQualifiedName~Goal"`：434 通过 / 0 失败。
  - `dotnet test Composition.Tests --filter "FullyQualifiedName~Goal|FullyQualifiedName~HelpFlagCommandTests"`：188 通过 / 0 失败。
  - `dotnet test Brain.Prompts.Tests --filter "FullyQualifiedName~GoalDrivenSectionTests|FullyQualifiedName~SystemPromptSectionSnapshotTests"`：6 通过 / 0 失败。
- 门禁：`Verify-JccaRegulation.py`、`Verify-DocMetadata.py`、`Verify-FeatureFlagCatalog.py`、`Verify-PromptYamlConsistency.py`、`Verify-SlashCommandPolicies.py`、`Verify-TaskNumbering.py`、`Verify-EnvCatalog.py`、`Verify-ConstClassification.py`、`Verify-NoLockPrimitives.py`、`Verify-ToolParamNames.py` 全部退出码 0。
- 真机进程收尾：mock 与 TUI 均已关闭，`jcc` 进程与 18420 端口监听均无残留。