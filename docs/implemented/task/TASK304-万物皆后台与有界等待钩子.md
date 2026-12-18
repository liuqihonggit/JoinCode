# TASK304 — 万物皆后台与有界等待钩子

- 状态：implemented（2026-12-18；权限预检与单泵等待语义修订见 [TASK306](TASK306-权限预检与等待语义收口.md)）
- 上游：[ADR 0221](../adr/architecture/0221-all-background-admission-and-bounded-wait-hook.md)、[ADR 0220](../adr/component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md)

## 1. 范围

| 做 | 不做 | 理由 |
|---|---|---|
| 非 `control` 业务工具全部后台准入 | 把 `tool_task_*` 控制面后台化 | 控制面是查询/停止的唯一入口 |
| `ToolTaskHost.Start` 非阻塞 | 杀死长时间工具 | 到期转后台，不重跑 |
| `tool_task_wait` 单泵等待 | 无界 `Task.WaitAsync` | 前台硬上限 |
| `tool_task_output` 默认非阻塞 | 保留 30s 默认阻塞 | 避免旧路径重新引入卡死 |
| 提示词全后台图例 + 工具描述启动方式 | 手写工具清单 | YAML 单一事实源 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `JCC_ALL_BACKGROUND` | `QueryEngine` 分流 | ✅ | ✅ 全后台慢工具用例 |
| `ToolTaskHost.Start` `Task.Run` | 所有业务工具 | ✅ | ✅ `ToolTaskHostTests` |
| `tool_task_wait` 控制面工具 | `ToolTaskToolHandlers` / system 组 | ✅ | ✅ `Wait_RunningTask_ReturnsProgressAfterOnePumpWithoutError` |
| `tool_task_output` 默认非阻塞 | 旧调用方 | ✅ | ✅ 既有输出用例 |
| `ControlToolBudgetMs` 控制面硬超时 | `QueryEngine.InvokeForegroundAsync` | ✅ | ✅ `QueryEngineExecutionClassTests` 16 通过 |
| 提示词全后台图例 | `ToolsSection` | ✅ | ✅ `Brain.Prompts.Tests` |
| 工具描述启动方式 | 基础工具 / MCP 描述 | ✅ | ✅ Provider 测试 + 全仓编译 |

## 3. 改动文件

```
modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs
modules/cognition/brain_query/configuration/QueryEngineConfig.cs
modules/cognition/brain_query/query2/token_budget/core/QueryEngine.cs
modules/cognition/brain_query/query2/token_budget/core/QueryEngine.ToolExecution.cs
modules/cognition/hands_core/tool_handlers/core/task_host/ToolTaskHost.cs
modules/cognition/hands_core/tool_handlers/system_tools/task_host/ToolTaskToolHandlers.cs
modules/abstractions/abstractions_primitives_utils/src/constants/tool_names_ext/ToolTaskName.cs
modules/abstractions/abstractions_primitives_tools/src/cli_nodes/execution/ToolExecutionPolicy.cs
modules/cognition/prompts/sections/tools/ToolsSection.cs
resources/prompts/sections/tools/tools.yml
resources/tools/cli_groups.yaml
resources/tools/tool_execution.yaml
resources/tools/policies/system.yaml
resources/config/feature_flags/params-tools.yaml
modules/tools/cli_nodes/groups/system/node.yaml
modules/tools/cli_nodes/groups/system/help.txt
```

## 4. 验收记录

**编译**：`Build-AllDomains.ps1 -Changed` 升级全仓，239 个项目通过，用时 02:03.91（首次 01:46.37）。

**测试**（全量）：

| 项目 | 结果 |
|---|---|
| `Brain.Other.Tests` | 709 通过（含全后台慢工具与闹钟标记） |
| `Hands.ToolHandlers.Tests` | 781 通过（含 `tool_task_wait`） |
| `Brain.Prompts.Tests` | 232 通过 |
| `Abstractions.Primitives.Tools.Tests` | 189 通过 |
| `Llm.Tests` | 625 通过 |
| `Composition.Tests` | 1707 通过 |
| `Mcp.Tests` | 445 通过 |
| `McpToolDispatch.Tests` | 544 通过 |

**真机**：

`jcc.exe prompt --section tools`（原样节选）：

```
本次运行采用“万物皆后台”：所有业务工具都会先启动后台并立即返回 task_id；〔control〕是控制面例外（tool_task_* 等），仍立即执行，不能自己再被后台化。…需要结果用 `tool_task_wait`（每次只泵送一个短窗口，不会无限阻塞）…
```

`jcc tool find tool_task_wait`（原样）：

```
查询: tool_task_wait  |  目录: D:\project\w1\modules\tools\cli_nodes\groups
命中 1 个节点（节点 exe 加 -h 看完整参数）:
  system         [system] …
      · tool_task_wait                 Agent 功能，jcc 内执行
```

`jcc tool help file`（原样节选）：`read  local〔sync〕`、`write local〔sync〕`。

**未验证**：真实 LLM 多轮（当前 DeepSeek Key 401、Hub 无凭据；用户已明确本轮允许模拟）。