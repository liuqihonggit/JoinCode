# TASK355 供应商差异父类子类抽象

- 状态：已完成
- 日期：2026-12-24
- 范围：`modules/tools/cli_nodes`、`modules/composition`、`modules/cognition`、`modules/guard/guard_configuration`、`modules/llm/core`、`modules/abstractions/ai`

## 目标

不删除任何供应商功能，将残留的供应商/协议专属分支收敛为「统一父类承载公共流程与契约 + 供应商/协议子类承载实现与差异」，并把过时重复实现归档到 `.xxx/`。

## 落地清单

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `CliNodeLlmClientBase` + `OpenAiCompatibleLlmClient` / `AnthropicLlmClient` / `UnsupportedProtocolLlmClient` | `web_fetch`、`code`、`media` 二级模型调用 | 父类统一 HTTP 超时、非 2xx 错误解析与异常出口；协议差异仅在子类 | 真机 `jcc tool call web web_fetch` 覆盖 openai-compatible、anthropic（`providers_llm/<vendor>/config.yml` 覆盖）与 unsupported 协议；前两者返回 mock 结果，unsupported 将可读错误反馈给调用方 |
| 统一参数 `CliNodeLlm.HttpTimeoutMs`（移除 `WebLlm`/`MediaLlm`/`CodeLlm` 三个分组键） | `params-tools.yaml`、`docs/reference/params.md`、`CliNodeLlm` | 二级模型超时不再按工具组复制 | `Verify-FeatureFlagCatalog.py` 通过（1180 参数）；`Sync-OrgReferenceDocs.py` 生成 params 文档 |
| `InstallGitHubAppCommandBase` + `GitHubActionsWorkflowProviderBase` + `AnthropicGitHubActionsProvider` | `/install-github-app` | 命令流程/选仓/选工作流/密钥写入全在父类；Claude App 地址、Secret 名、分支前缀、两套工作流 YAML 只在 Anthropic 子类 | `Composition.Tests` 45 通过；`Verify-ToolSurface.py` 与 `Verify-ToolExecutionPolicy.py` 通过 |
| `LlmWebSearchProviderBase` + `AnthropicSearchProvider`（配套 `AnthropicWebSearchCore` 只保留协议格式辅助） | `web_search` 搜索协调器 | 查询服务校验、提示词装配、ChatOptions 构建、调用与文本回退提取在父类；Anthropic 只需声明协议判定、提示词/schema 与元数据提取 | `Hands.Api.Tests` 106 通过（1 条真实网络 E2E 跳过） |
| `ProviderDefinitionBase` + `OpenAiCompatibleProviderDefinition` / `AnthropicCompatibleProviderDefinition` / `AzureProviderDefinition` / `JevProviderDefinition` | `ProviderDefinitionRegistry`、`SettingsMapper`、登录/切换供应商 | 模型目录、别名、能力与默认字段公共逻辑上移；子类只声明协议认证/端点/身份差异；归档过时重复类 `AnthropicProviderDefinition`、`OpenAICompatibleProviderDefinitionBase` | `Guard.Config.Tests` 全量 1557 通过 |
| `ProtocolProviderDefaultsBase` + `OpenAiCompatibleProtocolDefaults` / `AnthropicProtocolDefaults` / `AzureProtocolDefaults` / `OpenAiResponsesProtocolDefaults` / `AgnesProtocolDefaults` | `FallbackProviderDefinition` | 回退定义不再内嵌协议 switch，按协议选择默认策略子类 | `Llm.Tests` 中 `FallbackProviderDefinitionTests` 51 通过 |
| `CacheTtlPolicyBase` + `DashScopeCacheTtlPolicy` / `DeepSeekCacheTtlPolicy` / `AnthropicCacheTtlPolicy` | `CacheTtlResolver` | host 匹配与 TTL 差异拆到策略子类，目录按序匹配 | `Build-AllDomains.ps1` 240 项目通过 |
| `EndpointHintProviderBase` + `LocalEndpointHintProvider` / `OpenAiEndpointHintProvider` / `AnthropicEndpointHintProvider` | `ChatErrorHandlingMiddleware` | 端点提示由解析器遍历子类，中间件不再硬编码品牌判断 | `Pipelines.Tests` 32 通过 |
| 命名中性化 | `ChromeAutomationSection`、`PromptSuggestionFilter` | `ClaudeInChromeSkillHint*` 改为 `SkillHint*`，`ClaudeVoiceRegex` 改为 `AssistantVoiceRegex`，输出不变 | `Hands.Api.Tests` / `Verify-StyleGate.py` 通过 |

## 验证记录

- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed` → `通过：240 个项目，用时 01:45.78`，退出码 0。
- 门禁：`Verify-StyleGate.py`、`Verify-ToolSurface.py`、`Verify-FeatureFlagCatalog.py`、`Verify-ToolExecutionPolicy.py`、`Verify-ToolGroupNodes.py`、`Verify-CliNodeInheritance.py`、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py` 全部退出码 0。
- 测试：`Guard.Config.Tests` 1557/1557；`Hands.Api.Tests` 106 通过/1 跳过；`Composition.Tests` 45 通过；`Pipelines.Tests` 32 通过；`Llm.Tests` Fallback 51 通过。
- 真机：`jcc.exe tool call web web_fetch --url http://127.0.0.1:38991/page --prompt summarize` 在 openai-compatible、anthropic、unsupported 三种配置下分别返回 `{"summary":"MOCK_SUMMARY",...}`、`{"summary":"MOCK_SUMMARY",...}` 与 `[LLM processing failed: [ArgumentException] 当前 LLM 协议 'openai-responses'...不支持二级模型调用]`，退出码均为 0（工具内错误按约定回传调用方）。
- 未验证路径：真实公网 Anthropic / OpenAI 接口调用（使用本地 mock HTTP server 验证协议适配与错误感知）。