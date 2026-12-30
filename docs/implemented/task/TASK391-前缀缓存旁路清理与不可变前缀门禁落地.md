# TASK391 — 前缀缓存旁路清理与不可变前缀门禁落地

> 根因：[ADR 0267](../adr/cli_jcc/0267-tool-placement-host-exec-and-static-base-tools.md) 已把协议 `tools` 固定为 9 个静态基础工具，但旧 MCP 工具发现链路仍活着：`DeferredTools` / `FilterDeferredTools` / `DiscoveredToolSet` 逐轮改写 `request.Tools`，`McpToolSyncBridge` 运行期改写系统消息，`McpServerSection` 为无消费点死代码。同时 `AnthropicCacheProtocol` 把断点打在 `tools[^1]` 上，工具数组一变即从 tools 起全前缀 miss。同一件事存在多个真相源，且运行期信号绕过了「只追加聊天记录」的统一通道。
> 触发条件：落地「除了压缩上下文，不允许任何运行期破坏前缀缓存」的不变量时适用；与 [ADR 0267](../adr/cli_jcc/0267-tool-placement-host-exec-and-static-base-tools.md) §1 前缀稳定不变量配套。
> 有效期：2027-12-30（到期复审；条件变化即重估）

- 状态：已完成
- 关联：[ADR 0267](../adr/cli_jcc/0267-tool-placement-host-exec-and-static-base-tools.md) · [ADR 0266](../adr/cli_jcc/0266-tool-exposure-registry-and-composable-gates.md) · [TASK390](TASK390-工具进程放置分层与宿主exec调度落地.md)

## 1. 清理清单（逐条打勾）

### P1 断动态 tools 数组注入（最高优先级）

- [x] **1. `request.Tools` 恒定化**：`modules/llm/core/adapters/llm/query_services/anthropic/AnthropicQueryService.Request.cs` 删除 `FilterDeferredTools` 分支、`web_search_tool` 追加、`FilterDeferredTools`/`BuildDeferredToolDefinitions`/`BuildToolSearchToolDefinition` 死方法；`request.Tools` 恒为 `BuildBaseTools` + `ToolDiscoveryOrdering.PutToolSearchFirst`；`hasMcpTools` 由 `Contains('.')` 改为固定 `false`（9 个静态工具不含外部 MCP 名，缓存 scope 恒定）。
- [x] **2. `ChatOptions.DeferredTools` 装配断开**：`ChatOptionsFactory.cs`、`LoopInterventionMiddleware.cs`、`QueryEngine.ExecutionSettings.cs` 去掉 deferred 传递；`ChatOptions.DeferredTools` 属性归档或保留空默认。
- [x] **3. 回合后发现同步断开**：`QueryLoopMiddleware.cs` 的 `RunPostTurnCallbacksAsync` 删除 `SyncDiscoveredToolsFromHistoryAsync` 调用。
- [x] **4. `ToolSpecStore` 延迟/发现状态归档**：`ToolSpecStore.cs`、`ChatContextManager.cs`、`IChatContextManager.cs`、`ChatContextCommands.cs`、`IContextStores.cs` 删除 `_deferredTools` / `_discoveredTools` / `UpdateSpecs` 的 deferred 推导 / `SyncDiscoveredToolsFromHistoryAsync` / `GetDeferredTools` / `GetDiscoveredTools`；`UpdateToolSpecsAsync` 若仅由 MCP 桥调用则一并归档。
- [x] **5. MCP 工具规格写入链路归档**：`McpToolSyncBridge.OnToolsListChangedAsync`、`McpInitModule.cs` 与 `ServiceRegistration.Mcp.cs` 的 `ToolsListChanged` 订阅改为只 `RefreshKernelPluginsAsync`（不写 `ToolSpecStore`）。外部 MCP 工具发现由 `find_tools` + `ToolExposureAnnouncer` 公告承担。

### P2 断动态系统消息与死代码

- [x] **6. MCP 动态系统消息与死 Section 归档**：`modules/cognition/prompts/sections/tools/McpServerSection.cs`（零消费点）归档到 `.xxx/`；`McpToolSyncBridge.OnResourcesListChangedAsync` / `OnPromptsListChangedAsync` 与 `McpInitModule.cs` / `ServiceRegistration.Mcp.cs` 对应订阅归档（MCP 资源/提示变更走 `find_tools` 与聊天公告，不改前缀）。
- [x] **7. 运行期动态系统后缀收敛**：`SystemPromptMiddleware` 每轮 `ClearDynamicSystemMessagesAsync` + 重建 `dynamicSuffix`，配合 `MemoryRecallMiddleware` / `ReminderInjectionMiddleware` / `LspDiagnosticMiddleware` / `SessionStartContextMiddleware` 使 `AddDynamicSystemMessageAsync` 每轮写入 system 段，落在 `tools[^1]` 断点之前并使该断点失效。收敛为：启动期 `SystemPromptApplyStep` 可写前缀；运行期通知统一走聊天追加（append-only），不改写 system 段。

### P3 门禁、测试与验收

- [x] **8. 不可变前缀静态门禁**：新增 `non_deliverables_tools/scripts/Verify-ImmutablePrefix.py`（30s 上限），禁止运行期写入 `request.Tools`、`AddDynamicSystemMessageAsync`（启动期除外）、`UpdateToolSpecsAsync`、`DeferredTools`、`FilterDeferredTools`。
- [x] **9. 失效单测收敛**：按 ADR 0194 只守关键点，更新/归档 `CacheBreakMonitorTests`、`ChatOptionsFactoryTests`、`QueryLoopQueryBackendTests`、`McpToolSyncBridgeTests`、`QueryExecutionOverridesTests`、`ChatContextManagerThreePartTests` 中已失效断言；保留「前缀稳定」关键契约测试。
- [x] **10. 阶段性编译 + 真机验收一次**：主代理分阶段编译（不并行编译）；最终真机跑一次 `jcc` 会话与关键探针，确认 `tools` 恒 9、`CacheBreakMonitor` 无失效、门禁全绿，并附「关→开」二值证据（若涉及开关）。

## 2. 批次与退出判据

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 | 断动态 tools 数组（条目 1–5） | `request.Tools` 恒 9；源码无 `FilterDeferredTools` / `SyncDiscoveredToolsFromHistoryAsync` / `OnToolsListChangedAsync` 生产路径；主工程 0 错误 | 已完成 |
| P2 | 断动态系统消息与死代码（条目 6–7） | 运行期仅启动期 `SystemPromptApplyStep` 写系统前缀；`McpServerSection` 已归档 | 已完成 |
| P3 | 门禁 + 单测 + 真机验收（条目 8–10） | `Verify-ImmutablePrefix.py` 通过；相关测试全绿；真机二值探针 tools 恒 9、CacheBreakMonitor 无失效 | 已完成 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `request.Tools` 恒 9 静态基础工具、`hasMcpTools` 固定 false | `AnthropicQueryService.Request.cs` → `AnthropicCacheProtocol.AddCacheBreakpoints` | 是 | 是（`Llm.Tests` 626/626；`Probe-ToolExposureGate.py` gate-off / gate-on 两臂 tools 恒 9） |
| `ChatOptions` 无 deferred/discovered 字段 | `ChatOptionsFactory` / `LoopInterventionMiddleware` / `QueryEngine.ExecutionSettings` | 是 | 是（`Brain.Context.Tests` 1103/1103；`Brain.Other.Tests` 853/853） |
| `ToolSpecStore` 去 deferred/discovered、`UpdateToolSpecsAsync` 与命令归档 | `ChatContextManager` / `RecordPromptStateInternalAsync` / `CheckCacheBreakInternalAsync` | 是 | 是（`CacheBreakMonitorTests` 前缀稳定用例全绿，无运行期工具规格写入） |
| MCP 事件订阅只刷新 kernel.Plugins | `McpInitModule` / `ServiceRegistration.Mcp`，`McpToolSyncBridge` 与 DI 登记归档 | 是 | 是（`Composition.Tests` 1836/1836；真机 `jcc mcp_list` 197 工具正常） |
| `McpServerSection.cs` 与 `mcp_server.yml` 归档 | `sections.yaml` / 黄金快照 / `Verify-AiSlashMapWiring.py` | 是 | 是（`Brain.Prompts.Tests` 273/273；`Verify-PromptYamlConsistency.py` 通过） |
| `AppendRuntimeNoticeAsync` append-only 去重通道 | `SystemPromptMiddleware` 及 4 个 preprocess 中间件 | 是 | 是（`Brain.Context.Tests` 1103/1103；运行期无系统前缀写入） |
| `Verify-ImmutablePrefix.py` 静态门禁（30s 上限） | CI / 本地门禁 | 是 | 是（`[OK] 不可变前缀稳定`） |
| 真机前缀稳定与缓存断点二值验收 | `CacheBreakMonitor` / `Probe-ToolExposureGate.py` / `Probe-AiContextMapFlow.py` | 是 | 是（gate-off→gate-on 二值证据；`tools_field_never_changes=true`；`dynamic_tools_never_in_tools_field=true`） |

## 4. 已执行验证（2026-12-30）

- 阶段性编译：`dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore`（P1+P2 后、P2 后各一次）：0 警告 0 错误。
- 全量编译：`dotnet build build/sln/JoinCode.slnx -c Debug -v:q`：0 警告 0 错误（240 项目）。
- 关键测试套件：`Brain.Context.Tests` 1103/1103、`Llm.Tests` 626/626、`Brain.Other.Tests` 853/853、`Composition.Tests` 1836/1836、`McpToolDispatch.Tests` 572/572、`Brain.Prompts.Tests` 273/273、`Hands.Api.Tests` 427/427（跳过 1）。
- 静态门禁：`Verify-ImmutablePrefix.py`、`Verify-DocMetadata.py`、`Verify-JccaRegulation.py`、`Verify-ToolSurface.py`、`Verify-PromptYamlConsistency.py`、`Verify-ExecutionToolRegistry.py`、`Verify-AiSlashMapWiring.py`、`Verify-ComponentReferences.py` 全部通过。
- 真机二值验收（`Probe-ToolExposureGate.py`）：
  - `gate-off`：`{"passed": true, "tools_field_never_changes": true, "never_announced": true}`，3 次请求 tools 恒为 9 个静态基础工具，exposure_count=0。
  - `gate-on`：`{"passed": true, "tools_field_never_changes": true, "announced_after_error_in_history": true, "announcement_is_user_message": true, "announcement_persisted_next_turn": true}`，3 次请求 tools 恒 9，报错后 exposure_count 0→1 且为 user 消息、次轮持久。
- 真机动态工具链路（`Probe-AiContextMapFlow.py --arm ai-on` / `--arm map-on --stage p3`）：`dynamic_tools_never_in_tools_field=true`、`tools_field_stable_static_base=true`、`slash_call_announced_in_history=true`、`recall_map_announced_after_pointer=true`。
- 真机宿主：`jcc.exe mcp_list` 返回 `ok:true, total_count:197`，宿主启动与注册表正常。
- 归档清单（`.xxx/`）：`McpToolSyncBridge.cs`、`McpServerSection.cs`、`mcp_server.yml`、`McpToolSyncBridgeTests.cs`，均按 ADR 0008 移动归档未删除。
