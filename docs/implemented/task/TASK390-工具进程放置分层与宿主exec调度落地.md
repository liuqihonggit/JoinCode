# TASK390 — 工具进程放置分层、静态九基础工具与宿主 exec 调度落地

> 根因：工具调用被拆成「分组 exe 启动新的 jcc 进程转发宿主」与「动态工具靠 `jcc tool call` 新进程执行」，宿主状态（TODO、蜂群、上下文压缩、门控、权限、MCP 连接）留在宿主进程，子进程既拿不到也不能操作；同时 `tools` 数组与系统提示词必须逐请求稳定，不能靠动态注入工具或重建 MCP 工具集来送达新工具。
> 触发条件：落地 [ADR 0267](../adr/cli_jcc/0267-tool-placement-host-exec-and-static-base-tools.md)（逐工具/逐组 `placement` + `state_scope` 登记、9 个静态基础工具、宿主 `exec` 调度、分组 exe 只保留 local/delegate、门控与外部 MCP 走聊天公告 + `exec`）时适用。
> 有效期：2027-12-30（到期复审；条件变化即重估）

- 状态：已完成
- 关联：[ADR 0267](../adr/cli_jcc/0267-tool-placement-host-exec-and-static-base-tools.md) · [ADR 0266](../adr/cli_jcc/0266-tool-exposure-registry-and-composable-gates.md) · [ADR 0157](../adr/cli_jcc/0157-tool-exposure-data-driven-node-cli.md) · [TASK389](TASK389-工具暴露统一登记表与可组合门控落地.md)

## 1. 批次

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 文档先行 | 新建 ADR 0267；ADR 0266 / ADR 0157 / TASK389 顶部加后续修订指引；`doc_metadata.yaml` 登记 0267；`docs/README.md` 更新 ADR 计数与地图 | `Verify-DocMetadata.py` / `Verify-JccaRegulation.py` 通过 | 已完成 |
| P2 登记表 v4 | `tool_exposure.yaml` 679 工具逐项 `placement` / `state_scope`、`groups:` 15 组声明；`base.yaml` 扩为 9 个静态基础工具（`read`/`write`/`edit`/`bash`/`exec`/`todo`/`compact_context`/`swarm`/`find_tools`）；13 个分组 `node.yaml` 与 `cli_groups.yaml` 带组级与逐工具放置元数据；`migrate_mcp_tools_to_cli_nodes.py` / `generate_slash_cli_node.py` 可复现生成 | 契约测试锁 679/15 组/9 基础工具/placement 校验；`Verify-ToolGroupNodes.py` 通过 | 已完成 |
| P3 宿主内聚 | 新增 `ToolPlacement` / `ToolExposureAccess`；`BaseAgentToolHandlers` 实现 `exec`/`find_tools`/`todo`/`compact_context`/`swarm`；`McpCommand.RequiresWholeRegistry` 纳入 `exec`/`find_tools`；`CliToolCommand` 的 host 工具（含 slash 组）全部在当前进程执行，新增 `RunSlashToolInProcessAsync` | `dotnet build JoinCode.csproj` 0 警告 0 错误；`McpToolDispatch.Tests` 572/572 | 已完成 |
| P4 去转发 | `CliNodeRunner` 删除启动宿主转发与 `JCC_HOST_EXE`/`HostVerb`/`HostNameNormalizer` 字段；非 local/delegate 工具直接报错并指引宿主 `exec --tool <id> --args '{...}'`（命令行 `jcc tool call exec ...`）；斜杠组去掉转发配置 | 分组 exe 真机不再启动新 jcc；`CliNodeRunner` 帮助文案改为 in_process | 已完成 |
| P5 提示词与探针 | `tools.yml` 改写为 9 基础工具与三层调用规则；`EffectiveTools.InvocationHint` 按 placement 输出 `exec` / `bash jcc-tool-*`；探针期望更新为 9 基础工具，Mock 模型改用宿主 `exec` 调 `slash_call` / `recall_map` | `Brain.Prompts.Tests` 273/273；`Probe-ToolExposureGate` gate-off/on/window-on 通过；`Probe-AiContextMapFlow` ai-on/map-on(p3) 通过；`Probe-CliPreflight` on 通过 | 已完成 |
| P6 宿主物理剥离 | `McpToolDispatchGenerator` 对 `JoinCode.Composition` 按 `tool_exposure.yaml` 过滤 `process` 工具（保留 `base.yaml` 的 `bash`）；50 个纯 `process` 旧 handler 文件迁出宿主项目，归档到 `JoinCode.LegacyProcessToolHandlers` 测试专用程序集；6 个相关测试项目改引用归档程序集；`resources/jcca/layers.yaml` 登记归档项目为 L4 | jcc 输出目录无 `JoinCode.LegacyProcessToolHandlers.dll`；`JoinCode.Hands.Core.dll` 无 `GitToolHandlers`/`SearchToolHandlers`；`jcc mcp_list` 总数由 411 降至 197 且不含 `git_status`/`desktop_click`，仍含 `bash`/`read`；`Verify-JccaRegulation.py` 通过 | 已完成 |
| P7 CI 修复 | 6 个情景模式 `[Scenario]` 元数据回归宿主 `hands_core/scenarios/*ScenarioRegistration.cs`（旧 handler 不再声明）；常量台账两条迁移文件路径同步；`modules/tools/README.md` 补归档项目行 | `Hands.Tests` 421/421；`Verify-ConstClassification.py` 通过（391 项）；ArchitectureGate 模块文档 16/16；CLI 模块顺序门禁全套脚本通过 | 已完成 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ToolPlacement` / `ToolStateScope` / `ToolGroupPlacement` | `ToolExposureManifest` → `EffectiveTools` / `EffectiveTools.InvocationHint` / `ToolExposureAccess` / `BaseAgentToolHandlers` | 是 | 是（`ToolExposureContractTests` 270/270；`EffectiveToolsTests`） |
| `tool_exposure.yaml` schema v4（679 工具 + 2 动态 + 15 组） | `ToolExposureManifest.LoadDefault`、`ToolCatalog`、`BaseToolRegistry` | 是 | 是（`ToolExposureContractTests` 等集校验、门控特例、placement/state_scope 合法性） |
| 9 静态基础工具与 `BaseAgentToolHandlers` | 模型 `tools` 字段（恒为 9 个固定基础工具）、`exec` / `find_tools` / `todo` / `compact_context` / `swarm` | 是 | 是（`BaseToolRegistryTests`、`McpToolDispatch.Tests` 572/572；真机 `find_tools`/`exec --tool todo`/`exec --tool git_status` 拒绝/`swarm` 开关拒绝/`compact_context` 开关拒绝） |
| `CliToolCommand` 宿主进程内执行 | `jcc tool call <组> <工具>`、slash host 工具入队 | 是 | 是（`Probe-AiContextMapFlow` ai-on 真机经 `exec` 调 `slash_call` 入队并完成 compact；`map-on p3` 经 `exec` 调 `recall_map` 读回原文） |
| `CliNodeRunner` 去宿主转发 | 13 个分组 exe 真机调用 | 是 | 是（`jcc_tool_agent` 构建并真机运行 `round_gate` 未启动新 jcc；源码无 `JCC_HOST_EXE` 转发路径） |
| `migrate_mcp_tools_to_cli_nodes.py` / `generate_slash_cli_node.py` | 13 组 `node.yaml` 与 `cli_groups.yaml` 重建 | 是 | 是（索引重生成后 `Verify-ToolGroupNodes.py`、`Verify-SlashCommandPolicies.py` 通过，diff 稳定） |
| 提示词 `tools.yml` 与探针 | 模型首轮提示词、错误公告、`Probe-*` | 是 | 是（`Brain.Prompts.Tests` 273/273；`Verify-PromptYamlConsistency.py` 通过；三探针通过） |
| 宿主注册表生成期放置过滤 | `McpToolDispatchGenerator.FilterHostRegistryHandlers` ← `Composition.csproj` 的 `AdditionalFiles` | 是 | 是（`jcc mcp_list` 197 个工具，无 process 工具，含 `bash`/`read`） |
| 纯 process 旧 handler 物理剥离 | `modules/tools/legacy_process_tool_handlers` 归档程序集 ← 6 个测试项目引用；生产项目零引用 | 是 | 是（jcc 输出无归档程序集；宿主程序集无已迁移 handler 类型；`Verify-JccaRegulation.py` 通过） |

## 3. 已执行验证（2026-12-30）

- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`：240 个项目通过（含经测试项目引用构建的 `JoinCode.LegacyProcessToolHandlers`）。
- `dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore`：0 警告 0 错误；`jcc mcp_list` 为 197 个工具，无 `git_status` / `desktop_click` 等 `process` 工具，仍含 `bash` 与 `read`；`artifacts/bin/JoinCode/Debug/net10.0` 不含 `JoinCode.LegacyProcessToolHandlers.dll`。
- `McpToolDispatch.Tests`：572/572；`Composition.Tests` 的 `HostToolRegistryPlacementTests`：1/1；`Hands.ToolHandlers.Tests`：855/855；`Guard.Security.Tests`：1573/1573（跳过 2）；`Mcp.Tests`：456/456；`Vision.Tests`：142/142；`Vault.Other.Tests`：408/408。
- 真机路由：`jcc tool call git git_status` 由独立分组 exe 执行成功；`jcc tool call exec --tool git_status --args '{}'` 按放置规则拒绝并指引 `bash` 调用 `jcc-tool-git git_status`；`Probe-ToolExposureGate.py` 的 gate-off / gate-on / window-on 全部通过（tools 字段三阶段恒为 9 个基础工具）。
- `Abstractions.Primitives.Tools.Tests`：270/270；`Brain.Prompts.Tests`：273/273；`McpToolDispatch.Tests`：572/572。
- CI 修复复验：`Hands.Tests` 421/421（`ScenarioRegistry` 8 个情景与桌面菜单相关 13 个失败清零）；`Verify-ConstClassification.py` 391 项通过；CLI 模块顺序门禁 24 个脚本全部通过；ArchitectureGate 模块文档 16/16、JCC12011=0。
- 静态门禁：`Verify-ToolGroupNodes.py`（live）、`Verify-ToolSurface.py`、`Verify-ToolParamNames.py`、`Verify-ExecutionToolRegistry.py`、`Verify-AiSlashMapWiring.py`、`Verify-PromptYamlConsistency.py`、`Verify-SlashCommandPolicies.py`、`Verify-ToolExecutionPolicy.py`、`Verify-ToolExecutionMiddlewareWiring.py`、`Verify-DocMetadata.py`、`Verify-JccaRegulation.py` 全部通过。
- 真机探针：`Probe-ToolExposureGate.py` gate-off（system 组 79、tools 恒 9 基础）、gate-on（system 组 75、tools 恒 9 基础、错误后公告、次轮持久）、window-on 均通过；`Probe-CliPreflight.py --arm on` 通过；`Probe-AiContextMapFlow.py` ai-on / map-on --stage p3 通过。