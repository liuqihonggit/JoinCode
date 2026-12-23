# TASK352 清理供应商专属工具设计与网页能力解耦

- 状态：completed
- 日期：2026-12-24
- 关联：[ADR 0138](../adr/component_strategy/0138-web-search-multi-provider-fallback.md)、[ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md)

## 目标

1. 清除工具层与供应商品牌绑定的专属设计：删除 `IProviderDefinition.SupportsWebSearch` 品牌能力旗标，工具描述不再声明「requires Anthropic provider」，`web_search` 对所有 LLM 供应商始终可见可调。
2. 网页搜索/抓取能力与当前 LLM 供应商解耦：LLM 用 A 供应商，搜索/抓取可用 B 供应商；不支持时由运行时把结构化错误返回给 LLM，而不是在静态描述里提前注释。
3. 工具描述不出现品牌对齐注释（清理 `media`/`desktop` 描述中的「对齐 Claude …」）。
4. 把「工具声明不得含供应商专属文案」落成门禁检查（`Verify-ToolSurface.py` 表5）。

## 清单

- [x] 删除 `IProviderDefinition.SupportsWebSearch` 及 `OpenAICompatibleProviderDefinitionBase` / `AnthropicCompatibleProviderDefinition` / `AnthropicProviderDefinition` 覆写
- [x] `AnthropicSearchProvider` 可用性改按 `ProtocolKind.Anthropic` + 查询服务判定；不满足时返回失败，由 `SearchProviderCoordinator` 继续尝试下一供应商
- [x] `web_search` 描述清理：`WebToolHandlers.cs`、`groups/web/node.yaml`、`groups/web/help.txt`、`resources/tools/tool_catalog.yaml`
- [x] `triple_click` / `hold_key` / `scroll` / `key_press --repeat` 描述去品牌化：`DesktopInputToolHandlers.cs`、`groups/media/node.yaml`、`groups/media/help.txt`、`resources/tools/tool_catalog.yaml`
- [x] 测试适配：`AnthropicSearchProviderTests`、`ProviderDefinitionPolymorphismTests`
- [x] 门禁：`Verify-ToolSurface.py` 增表5 中立性检查
- [x] 全仓编译、受影响测试、真机验收

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 删除 `IProviderDefinition.SupportsWebSearch` 品牌能力旗标 | 供应商定义实现 / `AnthropicSearchProvider` | 是 | 是：全仓 240 项目编译通过；`ProviderDefinitionPolymorphismTests` 26/26、`Guard.Config.Tests` ProviderDefinition 88/88 通过 |
| `AnthropicSearchProvider` 按协议判定可用性与失败返回 | `SearchProviderCoordinator` 链 | 是 | 是：`AnthropicSearchProviderTests` 11/11 通过；搜索相关测试 74 通过 + 1 跳过（既有 DuckDuckGo E2E） |
| `web_search` 与 `web_fetch`/`web_to_markdown` 能力与 LLM 供应商解耦 | `WebToolHandlers` / `WebService` / `SearchProviderCoordinator` / `IWebFetchProvider` 链 | 是 | 是：真机 `jcc tool find web_search` 输出无专属文案；`jcc mcp_call web_search` 在供应商不可用时返回 `execution_failed` 诊断；`jcc mcp_call web_to_markdown url=https://example.com` 在 DeepSeek Fetch 401 后自动回退本地管道成功 |
| 工具描述去品牌注释（media/desktop） | `node.yaml` / `help.txt` / `tool_catalog.yaml` / `[McpTool]` 特性 | 是 | 是：`Verify-ToolSurface.py --live` 通过（表5 `[OK] 工具描述无供应商专属文案`） |
| 表5 中立性门禁 | `Verify-ToolSurface.py`（`ci-unit-tests.yml` 已调用） | 是 | 是：真机运行返回 0；正则对含「requires Anthropic provider」样例命中、对中性摘要不命中 |

## 验证记录

- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed`：退出码 0，240 个项目通过（用时 00:51.67）。
- `dotnet test modules\cognition\hands_api_tests\Hands.Api.Tests.csproj --no-restore --no-build --filter "FullyQualifiedName~AnthropicSearchProviderTests"`：11/11 通过。
- `dotnet test test\unit\host.tests\Host.Tests.csproj --no-restore --no-build --filter "FullyQualifiedName~ProviderDefinitionPolymorphismTests"`：26/26 通过。
- `dotnet test modules\cognition\hands_api_tests\Hands.Api.Tests.csproj --no-restore --no-build --filter "FullyQualifiedName~SearchProvider|FullyQualifiedName~WebService"`：74 通过 / 1 跳过 / 0 失败。
- `dotnet test modules\guard\guard_config_tests\Guard.Config.Tests.csproj --no-restore --no-build --filter "FullyQualifiedName~ProviderDefinition"`：88/88 通过。
- 门禁：`Verify-ToolSurface.py --live=artifacts/bin/JoinCode/Debug/net10.0`、`Verify-ToolExecutionPolicy.py`、`Verify-ToolGroupNodes.py`、`Verify-ToolNodes.ps1 -DeclarationsOnly`、`Verify-ToolParamNames.py`、`Verify-CliNodeInheritance.py`、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py` 全部退出码 0。

## 真机验收记录（2026-12-24）

- 环境：本地 Windows，`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`（`Build-AllDomains.ps1` 产物）。
- `jcc.exe tool find web_search --trust --json`：摘要为 `Search the web for up-to-date information`，无 `(requires Anthropic provider)`；退出码 0。
- `JCC_WEB_SEARCH_ALLOW_PUBLIC_FALLBACK=0 jcc.exe mcp_call web_search query="jcc cleanup test" --trust --json`：返回 `isError:true`，正文 `All search providers failed: DeepSeek(...401...)\n[诊断] query: "jcc cleanup test"`，轨迹 `DeepSeek:failed > Tavily:unavailable > ... > SubAgent:unavailable`；退出码 1（工具错误路径）。
- `jcc.exe mcp_call web_to_markdown url="https://example.com" --trust --json`：DeepSeek Fetch 401 后回退本地管道成功返回页面文本；退出码 0。
- 原始输出：`.xxx/logs/acc_tool_find_websearch.txt`、`.xxx/logs/acc_mcp_call_websearch.txt`、`.xxx/logs/acc_web_to_markdown.txt`、`.xxx/logs/gate_toolsurface_live.txt`。