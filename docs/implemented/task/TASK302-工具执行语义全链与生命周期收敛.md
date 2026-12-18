# TASK302 — 工具执行语义全链可见与生命周期收敛

- 状态：implemented（2026-12-18）
- 上游：[ADR 0220](../adr/component_strategy/0220-tool-execution-visibility-and-call-lifecycle-fsm.md)、[ADR 0221](../adr/architecture/0221-all-background-admission-and-bounded-wait-hook.md)、[ADR 0173](../adr/component_strategy/0173-tool-execution-semantics-registry.md)、[TASK304](TASK304-万物皆后台与有界等待钩子.md)
- 背景：TASK303（初版）只覆盖了配置、组目录和部分测试路径，模型真实请求链路的三个 Provider、动态 MCP、CLI `-h`、`/tools` 与 GUI 字段没有全部接通；backend 同步完成还存在“Pending 文本 + Completed 状态”的竞态。

## 1. 范围

| 做 | 不做 | 理由 |
|---|---|---|
| 打开三个 Provider 的原生 `tools` 描述链路 | 重写 638 条执行位配置 | 本轮补“可见面”，配置事实源不变 |
| 补齐动态 MCP / CLI `-h` / `/tools` / `McpToolSyncBridge` | 为每个 MCP 服务单独登记 | 动态集合走 `unregistered` 兜底 |
| 增加 `ToolInfo.ExecutionLabel` 可读文案 | 改 `ToolInfo.Execution` 机器记号契约 | 一个机器字段 + 一个展示字段 |
| 修复 backend 同步完成竞态 | 改 bounded 的“到期不杀”语义 | 竞态只在返回值/状态，不改变执行所有权 |
| 新增 `JCC_TOOL_LIFECYCLE_FSM` 开关与旧路径回退 | 引通用 FSM 框架 | 单消费者，轻量状态机即可 |
| `CancelSession` 走 lifecycle 取消迁移 | 改会话收尾清理策略 | 先写终态再触发令牌 |

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `BaseToolRegistry.Describe` + `ToolExecutionClassText.AppendToDescription` | OpenAI / Anthropic / Responses 的 `CollectBaseTools` | ✅ | ✅ `Llm.Tests` 的 3 个 `BuildBaseTools_MixedTools...` 用例断言描述含 `执行位：` |
| `ToolInfo.ExecutionLabel` + `LocalToolRegistry.ToToolInfo` | `/tools`、GUI、`McpToolSyncBridge` | ✅ | ✅ `LocalToolRegistryTests.GetToolInfo_ExposesExecutionClass`；`McpToolSyncBridgeTests`；真机 `/tools` 待记录 |
| `McpToolBridge` 从 `ToolInfo.ExecutionLabel` 追加动态 MCP 描述 | `McpInitModule` 的动态工具组 | ✅ | ✅ 编译通过；真实 MCP 动态工具待有服务时验收 |
| `CliToolHelp.AppendTools` / `CliNodeRunner.PrintToolHelp` | `jcc tool help`、`<exe> <tool> -h` | ✅ | ✅ `CliNodeRunnerTests` 全绿；真机 `jcc tool help` 待记录 |
| `ToolsSection.ExecutionSummary` 按可见工具过滤 + bounded 预算标签 | 系统提示词 `tools` 段 | ✅ | ✅ `Brain.Prompts.Tests`；真机 `jcc prompt --section tools` 待记录 |
| `JCC_TOOL_LIFECYCLE_FSM`（`JccFeatureFlag.ToolLifecycle`） | `QueryEngine` 生命周期接线 | ✅ | ✅ `Verify-FeatureFlagCatalog.py`：13 开关通过 |
| backend 同步完成返回真实结果 | `QueryEngine.ExecuteByExecutionClassAsync` | ✅ | ✅ `QueryEngineExecutionClassTests.BackendTool_CompletesSynchronously_ReturnsRealResultNotPending` |
| `CancelSession` 先写 lifecycle Cancelled | `ToolTaskHost` | ✅ | ✅ `ToolTaskHostTests` 全绿 |
| 状态机图/迁移表/开关表 | ADR 0220 | ✅ | ✅ ADR §1–§3 已更新 |

## 3. 改动文件

```
modules/abstractions/abstractions_primitives_tools/src/cli_nodes/BaseToolRegistry.cs
modules/abstractions/abstractions_primitives_tools/src/cli_nodes/execution/ToolExecutionPolicy.cs
modules/abstractions/abstractions_primitives_tools/src/cli_nodes/CliToolHelp.cs
modules/abstractions/abstractions_primitives_tools/src/cli_nodes/CliNodeRunner.cs
modules/abstractions/abstractions_models/models/models_tools/ToolInfo.cs
modules/abstractions/hands/tools/interfaces/ToolCallLifecycle.cs
modules/abstractions/abstractions_primitives_configuration/src/feature_flags/JccFeatureFlags.cs
modules/cognition/brain_query/query2/token_budget/core/QueryEngine.cs
modules/cognition/brain_query/query2/token_budget/core/QueryEngine.ToolExecution.cs
modules/cognition/hands_core/tool_handlers/core/registry/LocalToolRegistry.cs
modules/cognition/hands_core/tool_handlers/core/task_host/ToolTaskHost.cs
modules/cognition/prompts/sections/tools/ToolsSection.cs
modules/llm/core/adapters/llm/query_services/openai/OpenAIQueryService.cs
modules/llm/core/adapters/llm/query_services/anthropic/AnthropicQueryService.Request.cs
modules/llm/core/adapters/llm/query_services/responses/ResponsesQueryService.cs
modules/mcp/mcp_tool_handlers/bridge/McpToolBridge.cs
modules/composition/composition/dependency_injection/infrastructure/McpToolSyncBridge.cs
modules/composition/slash/hands/tools/ToolsCommand.cs
resources/config/feature_flags/flags.yaml
resources/prompts/sections/tools/tools.yml
```

## 4. 验收记录

**门禁**：

- `Verify-FeatureFlagCatalog.py`：`13 开关 / 6 阈值 / 1127 参数 / 97 TUI 参数`，exit 0。
- `Verify-ToolExecutionPolicy.py`：13 组 638 工具，`unregistered = bounded 120s`，exit 0。
- `Verify-PromptYamlConsistency.py`：88 个 yml 通过，exit 0。
- `Verify-LineEndings.py`：索引文本全部 LF，exit 0。

**测试**（全量，非筛选）：

| 项目 | 结果 |
|---|---|
| `Abstractions.Primitives.Tools.Tests` | 189 通过 |
| `Hands.ToolHandlers.Tests` | 780 通过 |
| `Brain.Other.Tests` | 706 通过 |
| `Llm.Tests` | 625 通过 |
| `Composition.Tests` | 1707 通过 |
| `Mcp.Tests` | 445 通过 |
| `Brain.Prompts.Tests` | 232 通过 |
| `McpToolDispatch.Tests` | 544 通过 |

**全仓编译**：`Build-AllDomains.ps1 -Changed` 升级全仓，`239 个项目通过，用时 00:14.22`（增量；首次 02:05.05）。

**真机**：

`jcc.exe prompt --section tools`（节选，原样）：

```
 - 工具后面的〔…〕是执行位…〔bounded 预算〕前台最多等这么久…
 - 本轮 tools 字段中始终注册的工具（共 10 个，无需再发现）：
   - read（FileRead）— …〔sync〕
   - bash（Bash）— …〔bounded 1m〕
 - github（jcc-tool-github，173 个）〔bounded 170 / backend 3〕…
```

`jcc tool help file`（节选，原样）：

```
子工具（local=本 exe 内实现，delegate=委托独立 exe，host=转发宿主执行）:
  apply_patch                      local〔sync〕
  read                             local〔sync〕
  write                            local〔sync〕
```

`jcc-tool-file.exe read -h`（节选，原样）：

```
file 分组 / read — 参数说明（复用现有 [McpToolParameter] 特性）
执行方式: local（本 exe 内零依赖实现）
执行位: sync｜前台等待，结果立即可用
```

**未验证路径**：真实 MCP 动态工具描述（需要可复现的外部 MCP 服务）；`JCC_TOOL_LIFECYCLE_FSM=false` 的旧路径在真机会话中的 A/B（代码路径已保留，单测/编译已过）；独立 `slash_call /tools` 没有工具注册表（返回“没有注册的工具”），交互式 `/tools` 需宿主会话，代码与 `ToolsCommandTest` 已覆盖。真实 LLM 多轮工具调用已用 `--input-format stream-json` 尝试两轮：D-ToT 前置检查先拦截，关闭 D-ToT 后 DeepSeek 环境 Key 返回 401，未取得 tool_use 事件，不能作为验收证据。