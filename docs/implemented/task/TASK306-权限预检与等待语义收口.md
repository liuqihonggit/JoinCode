# TASK306 — 权限预检与等待语义收口

- 状态：implemented（2026-12-18）
- 上游：[ADR 0221](../adr/architecture/0221-all-background-admission-and-bounded-wait-hook.md)、[ADR 0220](../adr/component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md)

## 1. 范围

| 做 | 不做 | 理由 |
|---|---|---|
| 全后台准入前做权限预检 | 把 ask/plan/unattended 全部工具强行前台 | 只有必要确认/拒绝的调用才占前台 |
| `tool_task_wait` 只保留 `pump_ms` | 继续暴露 `timeout_ms` | 实现本来就是单泵窗口，双参数语义误导 |
| 全后台文案写清“短窗口内完成则直接返回结果” | 继续说“立即返回 task_id” | 50ms 捕获窗口可能直接带回真实结果 |
| 删除 `QueryEngineConfig.AllBackground` | 保留第二个真相源 | 提示词与运行时统一走 `JCC_ALL_BACKGROUND` |
| MCP 工具重名安全取首个 | `ToDictionary` 直接抛异常 | 动态 MCP 名称不受本仓控制 |
| `tool_task_output block=true` 标注控制面硬超时 | 改控制面预算 | 硬条件优先，文案如实 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `PermissionPreflight` + `PrecheckPermissionAsync` | `QueryEngine.ExecuteByExecutionClassAsync` | ✅ | ✅ 拒绝不启动后台、确认回前台、放行继续后台 3 条用例 |
| `tool_task_wait(task_id, pump_ms)` | system 组 / 帮助 / 策略 | ✅ | ✅ `ToolTaskToolHandlersTests` 9 条通过 |
| 全后台图例与工具描述短窗口文案 | `ToolsSection` / `ToolExecutionClassText` | ✅ | ✅ `Brain.Prompts.Tests` 232 通过 |
| `JCC_ALL_BACKGROUND` 单一真相源 | `QueryEngine` / 测试 `EnvVarScope` | ✅ | ✅ `QueryEngineExecutionClassTests` 16 通过 |
| MCP 重名安全映射 | `McpToolBridge` | ✅ | ✅ `Mcp.Tests` 445 通过 |
| `tool_task_output` 控制面硬超时标注 | 帮助 / XML 注释 | ✅ | ✅ `Verify-ToolNodes` 声明与现实一致 |

## 3. 改动文件

```
modules/cognition/brain_query/configuration/QueryEngineConfig.cs
modules/cognition/brain_query/query2/token_budget/core/QueryEngine.cs
modules/cognition/brain_query/query2/token_budget/core/QueryEngine.ToolExecution.cs
modules/cognition/hands_core/tool_handlers/system_tools/task_host/ToolTaskToolHandlers.cs
modules/mcp/mcp_tool_handlers/bridge/McpToolBridge.cs
modules/abstractions/abstractions_primitives_tools/src/cli_nodes/execution/ToolExecutionClassText.cs
modules/abstractions/hands/tools/interfaces/ToolCallLifecycle.cs
modules/cognition/brain_other_tests/query/core/QueryEngineExecutionClassTests.cs
modules/tools/cli_nodes/groups/system/help.txt
resources/prompts/sections/tools/tools.yml
resources/tools/policies/system.yaml
resources/tools/policy_trust.yaml
docs/reference/env-vars.md
```

## 4. 验收记录

**编译**：`Build-AllDomains.ps1 -Changed` 升级全仓，239 个项目通过，用时 00:12.84。

**测试**：

| 项目 | 结果 |
|---|---|
| `Brain.Other.Tests` | 712 通过 |
| `Hands.ToolHandlers.Tests` | 781 通过 |
| `Brain.Prompts.Tests` | 232 通过 |
| `Abstractions.Primitives.Tools.Tests` | 189 通过 |
| `Mcp.Tests` | 445 通过 |
| `McpToolDispatch.Tests` | 544 通过 |

**门禁**：

- `Verify-ToolSurface`：四表一致
- `Verify-ToolExecutionPolicy`：638 工具通过
- `Verify-ToolNodes`：13 组 / 638 工具，声明与现实一致
- `Verify-PromptYamlConsistency`：88 个 yml 通过
- `Verify-LineEndings`：全部 LF
- `Verify-EnvCatalog`：156 项通过

**未验证**：真实 LLM 多轮（当前无有效供应商凭据；用户已允许模拟）。