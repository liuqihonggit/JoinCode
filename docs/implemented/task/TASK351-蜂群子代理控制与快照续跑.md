# TASK351 蜂群子代理控制与思考快照续跑

- 状态：completed
- 日期：2026-12-23
- 关联：[TASK349](TASK349-GoalSwarm蜂群编排落地.md)、[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)

## 目标

1. 蜂群节点由真实子代理（`IAgentService`）执行，节点状态区分 进行中/沟通/停止/已完成，并保留每轮思考记录快照。
2. 用户停止主代理（Esc/中断）时联动停止整个蜂群并暂停目标，快照不丢失。
3. 主代理可通过 `swarm_control` 查看、停止、重启、屏蔽、解除屏蔽单个或一组子代理；重启从上次快照继续，屏蔽节点不参与调度与整体验收。
4. 自然语言诉求（如“我停止掉了这个蜂群了，除了 2 号其他都重启，因为 2 号跑偏了”）通过提示词和工具稳定落地。

## 清单

- [x] P1 模型与状态：`GoalNodeStatus.Communicating/Stopped`、`SwarmNodeState.AgentId/ConversationSnapshot/SnapshotUpdatedAt/IsBlocked/StopReason`、`SwarmControlRequest/Result`
- [x] P2 真实子代理与快照续接：`AgentSpawnOptions.ConversationSnapshot`、`ContextSetupMiddleware` 合并快照、`GoalEngine.Swarm` 每轮写回快照与 `AgentId`
- [x] P3 生命周期与节点控制：`GoalEngine.SwarmControl` 的 status/stop/restart/block/unblock、选择器 `NodeId`/`#1`/`1号`/标题、`all=true` + `except`
- [x] P4 主代理工具与展示：`swarm_control` 系统工具、`goal_get` 节点清单、`/goal status` 状态与下一步提示、`/goal_swarm --help`
- [x] P5 提示词：`goal_driven.yml` 蜂群子代理控制规则
- [x] P6 前端停止联动：`EngineTurnClient`/`EngineSession`、`BridgeServeLoop`/`BridgeServeCommand`、Native TUI 空闲双击 Esc
- [x] P7 测试、全仓构建、门禁与 JCC-A 二值真机验收

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 蜂群状态、快照与屏蔽模型 | GoalState 持久化 / GoalCommand / GoalToolHandlers | 是 | 是：`GoalSwarmTests` 8/8 通过 |
| 真实子代理 + 快照续跑 | GoalEngine.Swarm / ContextSetupMiddleware | 是 | 是：`GoalSwarmTests` 覆盖停止保留快照、重启从快照续跑、单节点停止→Unmet→重启；`ContextSetupMiddleware` 25 项通过 |
| 节点控制 `swarm_control` | GoalEngine.SwarmControl / GoalToolHandlers | 是 | 是：`GoalSwarmTests` 覆盖 block 后 `restart all+except` 仅恢复其余节点、Running→Communicating→Completed |
| 命令展示与提示词 | GoalCommand / GoalSwarmCommand / goal_driven.yml | 是 | 是：Composition Goal 相关 74 项通过；提示词一致性门禁通过 |
| 前端 Esc 联动停止蜂群 | EngineTurnClient / EngineSession / BridgeServeLoop / NativeTui LifecycleController | 是 | 是：`ExitSafetyTests` 11/11 通过（空闲空输入双击 Esc 触发中断） |
| GoalSwarm 开关（关闭→开启） | `JCC_GOAL_SWARM` / GoalSwarmCommand | 是 | 是：真实 `jcc.exe -p '/goal_swarm 验收测试目标'` 二值输出见下 |

## 二值真机验收记录（2026-12-23）

- 环境：本地 Windows，`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`（`Build-AllDomains.ps1` 产物）。
- 同一输入：`jcc.exe -p '/goal_swarm 验收测试目标'`。
- 关闭（`JCC_GOAL_SWARM=0`，退出码 0）：
  `GoalSwarm 开关已关闭，未启动蜂群目标；可使用 /goal 或开启 JCC_GOAL_SWARM`
- 开启（`JCC_GOAL_SWARM=1`，退出码 0）：
  `当前没有交互式会话，无法持续运行蜂群目标，未启动 GoalSwarm`
  `请在交互式终端运行 /goal_swarm <总目标>。`
- 差异：关闭时在开关入口直接拒绝；开启时通过开关检查进入命令参数与会话检查。
- 原始日志：`.xxx/logs/swarm-binary-acceptance-final.txt`。

## 验证记录

- `dotnet test modules\storage\clock_tests\Clock.Tests.csproj --no-restore --filter "FullyQualifiedName~GoalSwarmTests"`：8/8 通过。
- `dotnet test modules\llm\agents_tests\Agents.Tests.csproj --no-restore --filter "FullyQualifiedName~ContextSetupMiddleware"`：25/25 通过。
- `dotnet test modules\composition\composition_tests\Composition.Tests.csproj --no-restore --filter "FullyQualifiedName~Goal"`：74/74 通过。
- `dotnet test native_tui\tests\NativeTui.Tests\NativeTui.Tests.csproj --no-restore --filter "FullyQualifiedName~ExitSafetyTests"`：11/11 通过。
- `dotnet test modules\cognition\brain_prompts_tests\Brain.Prompts.Tests.csproj --no-restore --filter "FullyQualifiedName~GoalDrivenSectionTests|FullyQualifiedName~SystemPromptSectionSnapshotTests"`：7/7 通过。
- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`：退出码 0，240 个项目通过。
- 门禁：`Verify-JccaRegulation.py`、`Verify-DocMetadata.py`、`Verify-ToolSurface.py`、`Verify-SlashCommandPolicies.py`、`Verify-PromptYamlConsistency.py`、`Verify-ToolExecutionPolicy.py`、`Verify-StyleGate.py`、`Verify-ToolGroupNodes.py` 全部退出码 0。