# TASK349 GoalSwarm 蜂群 DAG 编排落地

- 状态：completed
- 日期：2026-12-23
- 关联：[TASK347](TASK347-Goal直接轮询闭环重构.md)、[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)

## 目标

1. 保留 `/goal` 单目标直接轮询闭环，新增 `/goal_swarm <总目标>` 作为上层蜂群编排：Planner 生成子目标 DAG，按依赖调度可复用的 GoalLoop 子目标并做节点级与整体级评估。
2. 子目标由 `GoalState.SwarmNodes` 承载，生命周期统一走 `/goal status|pause|resume|clear`，不新增第二套控制面。
3. 系统提示词加入 Intent Router：单目标走 `/goal`，多目标/有依赖走 `/goal_swarm`，纯问答不进 Goal；用户显式命令不被擅自改路由。
4. 新增 `GoalSwarm` 功能开关（父开关 `GoalLoop`），完成 JCC-A 关闭→开启二值真机验收。

## 清单

- [x] P1 模型与接口：`GoalMode`、`SwarmNodeState`、`GoalState.Mode/SwarmNodes`、`IGoalEngine.StartSwarmAsync`
- [x] P2 开关：`JccFeatureFlag.GoalSwarm`、`JccFeatureFlags.GoalSwarmEnabled`、`flags.yaml`、启动诊断
- [x] P3 规划器：`IGoalSwarmPlanner`/`GoalSwarmPlanner`（JSON DTO、唯一 ID、依赖存在、自依赖与环校验）、DI 装配
- [x] P4 引擎：`GoalEngine.Swarm.cs`（DAG 就绪调度、节点循环、上游结果注入、节点/整体评估、预算与失败收口）
- [x] P5 命令与工具：`/goal_swarm`、`GoalCommand` 状态展示、`GoalToolHandlers.GetGoalAsync` 蜂群输出、slash 策略与工具目录
- [x] P6 提示词：continuation 的 `swarm_node_prompt`、goal_driven 的 Intent Router、提示词快照
- [x] P7 测试：`GoalSwarmTests`、`GoalSwarmCommandTests`、`GoalDrivenSectionTests`、`HelpFlagCommandTests`
- [x] P8 全仓构建、门禁与真机二值验收

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| GoalSwarm 模型与 Planner | GoalEngine / GoalState / GoalJsonContext | 是 | 是：`GoalSwarmTests` 8/8 通过 |
| Swarm DAG 调度与评估 | GoalEngine.Swarm / ContinuationPromptBuilder | 是 | 是：`GoalSwarmTests` 覆盖依赖拓扑、上游注入、节点反馈续轮、预算耗尽、环与缺失依赖校验 |
| `/goal_swarm` 与生命周期展示 | GoalSwarmCommand / GoalCommand / GoalToolHandlers | 是 | 是：`GoalSwarmCommandTests`、`GoalCommandTest`、`HelpFlagCommandTests` 共 186 项通过 |
| Intent Router 提示词 | goal_driven.yml / 系统提示词快照 | 是 | 是：`GoalDrivenSectionTests` 与 `SystemPromptSectionSnapshotTests` 7 项通过 |
| GoalSwarm 开关（关闭→开启） | JCC_GOAL_SWARM / GoalSwarmCommand / GoalEngine | 是 | 是：ON 走 Planner→DAG 节点调度→整体评估并完成；`JCC_GOAL_SWARM=0` 与父开关 `JCC_GOAL_LOOP=0` 均拒绝启动且零 LLM 请求，见下方二值记录 |

## 二值真机验收记录（2026-12-23）

- 环境：本地 Windows，`jcc.exe`（`Build-AllDomains.ps1` 产物），临时 mock LLM `http://127.0.0.1:18420`，TUI 经 Windows Terminal 启动，工作目录 `.xxx/acceptance/work-swarm-on`、`work-swarm-off`、`work-swarm-off-total`。
- 输入（ON）：`/goal_swarm goal-swarm-test --verify verify-swarm --budget 100000`
  - `JCC_GOAL_LOOP=1`、`JCC_GOAL_SWARM=1`
  - mock 请求序列：`swarm-planner` → `swarm-node(node-a,轮1)` → `evaluator(1,未通过)` → `swarm-node(node-a,轮2)` → `evaluator(2,通过)` → `swarm-node(node-b,轮1)` → `evaluator(3,通过)` → `evaluator(4,整体通过)`
  - 校验：`check_swarm_requests.py` 10 项断言全部 PASS（Planner 注入总目标/验证；node-a 第 2 轮带“缺少验证证据”反馈；node-b 第 1 轮注入上游 `SWARM_NODE_node-a_ROUND_2`；整体评估包含 node-a/node-b）
  - `/goal status`：状态 已完成、轮数 3、模式 蜂群 DAG、子目标 2/2 已完成（node-a 轮 2，node-b ← node-a 轮 1）、评估器 验证通过
  - 截图：`.xxx/acceptance/wt-swarm-on-start.png`、`wt-swarm-on-after.png`、`wt-swarm-on-status.png`；请求日志：`requests-swarm-on.jsonl`
- 输入（OFF 子开关）：同一命令，`JCC_GOAL_LOOP=1`、`JCC_GOAL_SWARM=0`
  - 输出：`GoalSwarm 开关已关闭，未启动蜂群目标；可使用 /goal 或开启 JCC_GOAL_SWARM`
  - mock 请求数：0
  - 截图：`.xxx/acceptance/wt-swarm-off-after.png`
- 输入（OFF 父开关）：同一命令，`JCC_GOAL_LOOP=0`、`JCC_GOAL_SWARM=1`
  - 输出：`GoalSwarm 开关已关闭，未启动蜂群目标；可使用 /goal 或开启 JCC_GOAL_SWARM`
  - mock 请求数：0
  - 截图：`.xxx/acceptance/wt-swarm-off-total.png`
- 差异：ON 走蜂群 Planner 生成 DAG，node-a 经节点评估反馈两轮达成，node-b 带上游结果执行，最终整体评估完成；子开关 OFF 或父开关 OFF 均在命令入口拒绝启动，不产生任何 LLM 请求。

## 验证记录

- `dotnet test modules\storage\clock_tests\Clock.Tests.csproj --filter "FullyQualifiedName~GoalSwarm|FullyQualifiedName~GoalEngineLoopTests"`：8/8 通过；`--filter "FullyQualifiedName~Goal"`：438 项通过。
- `dotnet test modules\composition\composition_tests\Composition.Tests.csproj --filter "FullyQualifiedName~GoalSwarmCommandTests|FullyQualifiedName~GoalCommandTest|FullyQualifiedName~HelpFlagCommandTests"`：186 项通过。
- `dotnet test modules\cognition\brain_prompts_tests\Brain.Prompts.Tests.csproj --filter "FullyQualifiedName~GoalDrivenSectionTests|FullyQualifiedName~SystemPromptSectionSnapshotTests"`：7 项通过；全量：247 项通过。
- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`：退出码 0，240 个项目通过。
- 门禁：`Verify-FeatureFlagCatalog.py`、`Verify-PromptYamlConsistency.py`、`Verify-SlashCommandPolicies.py`、`Verify-EnvCatalog.py`、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py`、`Verify-TaskNumbering.py`、`Verify-ConstClassification.py`、`Verify-NoLockPrimitives.py`、`Verify-ToolParamNames.py` 全部退出码 0。