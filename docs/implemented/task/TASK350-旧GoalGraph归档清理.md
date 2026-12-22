# TASK350 旧 GoalGraph 归档清理

- 状态：completed
- 日期：2026-12-23
- 关联：[TASK347](TASK347-Goal直接轮询闭环重构.md)、[TASK349](TASK349-GoalSwarm蜂群编排落地.md)、[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)

## 目标

1. 将已被单目标 Goal Loop 与 GoalSwarm DAG 取代的旧 GoalGraph 实现、接口、配置与测试全部归档，不保留回退路径和第二套图引擎。
2. 保留仍被其他子系统使用的模型：`DirectionChange` 继续服务 DToT；`GoalNodeStatus` 收敛为蜂群节点状态枚举。
3. `/goal` 与 `/goal_swarm` 共享唯一总开关 `GoalLoop`：关闭时在启动入口拒绝并提示开启 `JCC_GOAL_LOOP`，开启时进入现行闭环。
4. 同步清理工具目录、权限策略、依赖注入装配、参数/环境变量词典、生成参考文档与门禁基线。

## 清单

- [x] 归档旧 GoalGraph 引擎、调度器、节点执行/重试链、旧模型、旧接口及旧测试共 51 个文件（移入 `.xxx/*.del`，未使用删除命令）
- [x] 保留 `DirectionChange.cs`（DToT 消费）并新建 `GoalNodeStatus.cs`；归档未再使用的 `GoalProgress.cs`、`GoalNodeKinds.cs`
- [x] 精简 `GoalEngine`：删除 Graph 定义、回退分支与进度投影；`StartAsync` 统一检查 `GoalLoop`
- [x] 精简 `ClockModule`、`engine.yaml`、`GoalJsonContext`、`GoalToolHandlers`、`SystemToolName`
- [x] 删除 `GoalDirectLoop` 开关；`flags.yaml` 开关 41→40，`params-storage.yaml` 参数 57→48
- [x] 工具与权限：删除 `goal_graph_define`，补齐 `/goal_swarm` 的工具组索引与 ask 档登记，重生成 `policy_trust.yaml`
- [x] 同步生成文档 `docs/reference/params.md`、`env-vars.md`、`modules.md` 与提示词快照
- [x] 更新 `Verify-EnvCatalog`、`Verify-NullForgivingBudget`、`Verify-ServiceClassification` 对应词典/基线

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 旧 GoalGraph 归档与引用清理 | `GoalEngine` / `IGoalEngine` / `ClockModule` / `engine.yaml` | 是 | 是：`Build-AllDomains.ps1` 240 个项目通过；`Clock.Tests` Goal 208 项通过 |
| `/goal` 总开关入口拒绝 | `GoalEngine.Commands.StartAsync` | 是 | 是：真机关闭→开启二值验收（见下） |
| 工具目录与权限对账 | `cli_groups.yaml` / `tool_catalog.yaml` / `tool_permissions.yaml` / `policies/*.yaml` | 是 | 是：`Abstractions.Primitives.Tools.Tests` 233 项通过；`McpToolDispatch.Tests` 556 项通过 |
| 提示词与生成文档同步 | `goal_driven.yml` / 提示词快照 / `docs/reference/*` | 是 | 是：`Brain.Prompts.Tests` 247 项通过；参考文档重新生成 |
| 门禁与基线 | 13 项 `Verify-*.py` | 是 | 是：`Verify-JccaRegulation` 等 13 项门禁退出码 0 |

## 二值真机验收记录（2026-12-23）

- 环境：本地 Windows，`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`（`Build-AllDomains.ps1` 产物），临时 mock LLM `http://127.0.0.1:18420`，Windows Terminal 启动 TUI；工作目录 `.xxx/acceptance/work-goal-on-archive`、`.xxx/acceptance/work-goal-off-archive`。
- 输入：两条记录均输入 `/goal goal-archive-loop --verify verify-goal --budget 100000`。
- 关闭（`JCC_GOAL_LOOP=0`）：
  - 输出：`目标执行失败：Goal 开关已关闭，请开启 JCC_GOAL_LOOP`
  - mock 请求数：0（`requests-goal-off-archive.jsonl` 未生成）
  - 截图：`.xxx/acceptance/wt-goal-off-archive-start.png`、`.xxx/acceptance/wt-goal-off-archive-after.png`
- 开启（`JCC_GOAL_LOOP=1`）：
  - mock 请求序列：`direct-round` 第 1 轮 → `evaluator` 未通过 → `direct-round` 第 2 轮 → `evaluator` 通过（共 4 条请求，`requests-goal-on-archive.jsonl`）
  - `/goal status` 输出：`已完成`、`轮数：2`、`评估器：验证通过`
  - 截图：`.xxx/acceptance/wt-goal-on-archive-start.png`、`.xxx/acceptance/wt-goal-on-archive-after.png`、`.xxx/acceptance/wt-goal-on-archive-status.png`
- 差异：关闭时命令入口立即拒绝且零 LLM 请求；开启时走直接轮询闭环并在两轮后由评估器判定达成，不再出现旧 Graph 路径请求。

## 验证记录

- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`：退出码 0，240 个项目通过。
- `dotnet test modules\storage\clock_tests\Clock.Tests.csproj --filter "FullyQualifiedName~Goal"`：208 项通过。
- `dotnet test modules\abstractions\abstractions_primitives_tools_tests\Abstractions.Primitives.Tools.Tests.csproj`：233 项通过。
- `dotnet test modules\mcp\mcp_tool_dispatch_tests\McpToolDispatch.Tests.csproj`：556 项通过。
- `dotnet test modules\cognition\brain_prompts_tests\Brain.Prompts.Tests.csproj`：247 项通过。
- 门禁：`Verify-JccaRegulation.py`、`Verify-DocMetadata.py`、`Verify-FeatureFlagCatalog.py`、`Verify-PromptYamlConsistency.py`、`Verify-SlashCommandPolicies.py`、`Verify-TaskNumbering.py`、`Verify-EnvCatalog.py`、`Verify-ConstClassification.py`、`Verify-NoLockPrimitives.py`、`Verify-ToolParamNames.py`、`Verify-AdrNumbering.py`、`Verify-ToolGroupNodes.py`、`Verify-NodeConsistency.py`、`Verify-NullForgivingBudget.py`、`Verify-ServiceClassification.py` 全部退出码 0。