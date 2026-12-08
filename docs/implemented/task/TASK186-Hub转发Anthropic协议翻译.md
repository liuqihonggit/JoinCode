# TASK186: Hub 转发 Anthropic 协议（OpenAI ⇄ Messages 双向翻译）

**状态**: 已交付  
**日期**: 2026-12-09  
**关联**: ADR 0155（AgentHubServer 架构）、ADR 0197（内置供应商预设）

## 背景

Hub 此前对 `protocol: anthropic` 的供应商也按 OpenAI 口径转发：请求恒打上游
`/v1/chat/completions`，请求体与响应体原样透传。Anthropic 上游只有 `/v1/messages`（content blocks
+ `x-api-key`），结果 Anthropic 供应商在 Hub 模式下全部 404，该协议一直是「目录能拉到模型、
一发消息就挂」的遗留限制（TASK185 审核时记录）。客户端 jcc 只会说 OpenAI Chat Completions，
所以翻译必须发生在 Hub 侧。

## 决策

1. 翻译层放在 Hub 工程（`modules/services/hub/server/`），**不反向依赖 LLM 模块**（依赖方向是上游 → Hub）；
   用 `JsonDocument` 读 + `Utf8JsonWriter` 写，AOT 安全、零字符串拼接。
2. 映射口径对齐客户端 `AnthropicQueryService` 直连路径：
   - system 消息 → `system` 字符串（多条以空行拼接）；
   - assistant `tool_calls` → `tool_use` blocks（arguments 非对象时包 `_raw` 保留原文）；
   - `tool` 角色消息 → `tool_result`，批量汇入一条 user 消息（含多模态图片块）；
   - `image_url` data URI → `image.source=base64`，外链 → `source=url`；
   - `tools`/`tool_descriptions`（两阶段加载扩展字段）→ `tools`，同名后者覆盖；`tool_choice` 字符串/对象映射；
   - `reasoning_effort` → `thinking.budget_tokens`（low/medium/high = 4000/10000/32000），
     预算 ≥ max_tokens 时抬高 max_tokens 避免 400；max_tokens 缺省 4096（同直连路径）；
   - 响应：text → `content`、thinking → `reasoning_content`、tool_use → `tool_calls`，
     stop_reason → finish_reason，usage 归一（Anthropic input 不含缓存，OpenAI prompt_tokens 是总输入）；
   - SSE：message_start → role 首块；text/thinking/input_json delta → 对应 OpenAI chunk 分片；
     message_delta → finish_reason + usage；message_stop → 补 `[DONE]`；error 事件 → OpenAI error 形状。
3. 非 2xx 时把 Anthropic 错误体翻成 OpenAI `{"error":{"message","type"}}`，客户端排障看到标准结构。
4. 顺带修复：Hub 聊天转发（两条路径）非流式响应写完未 `Response.Close()`，客户端读 body 会挂到超时
   （E2E 用例首先暴露该缺陷，属既有 bug）。

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| `AnthropicProtocolTranslator`（请求/响应/错误翻译） | `AgentHubServer.ForwardAnthropicAsync` | ✅ | ✅ 真机：curl 非流式 → `chat.completion`，content=`真机非流式`，usage 8/4/12 |
| `AnthropicStreamEventTranslator`（SSE 事件状态机） | 同上（`isStream` 分支） | ✅ | ✅ 真机：curl 流式 → role 首块 + 两段 content + `finish_reason:stop` + usage + `[DONE]` |
| protocol 路由分支（anthropic → `/v1/messages` + x-api-key/version） | `HandleChatCompletionsAsync` | ✅ | ✅ mock 捕获：`path=/v1/messages`、`api_key=accept-key-123`、`anthropic-version=2024-10-22`、`system="acceptance"`、`max_tokens` 缺省 4096 |
| 翻译层纯函数测试（11 例）+ SSE 状态机测试（5 例） | `hub_tests/AnthropicProtocolTranslatorTests`、`AnthropicStreamEventTranslatorTests` | ✅ | ✅ 58/58 通过 |
| 真实 HTTP 端到端（假 Anthropic 上游） | `hub_tests/AnthropicForwardingE2ETests` | ✅ | ✅ 非流式 + 流式 2 例通过 |
| 非流式响应未 Close 修复（两条转发路径） | `AgentHubServer.Requests.cs` | ✅ | ✅ E2E 由超时变通过 |
| Hub 测试端口分配（port 与 port+1 同时可绑定）+ 测试串行集合 | `hub_tests/HubTestPorts`、`HubServerCollection` | ✅ | ✅ 全量 58/58 稳定通过 |

## 已知限制（后续可做）

- 未翻译 `cache_control` 缓存断点：Hub 模式下 Anthropic 供应商无 prompt caching 优化（功能正确性不受影响）。
- `web_search_tool` / `context_management` 等 Anthropic 专有扩展字段不在 OpenAI 请求体中，Hub 模式下不可用（直连模式不受影响）。
- `anthropic-beta` 头不发送（翻译层未使用 beta 特性）。

## 验证命令

```
dotnet test modules/services/hub_tests/Hub.Tests.csproj          # 58/58
pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1          # 全部通过
# 真机：JCC_APP_DATA_FOLDER=<tmp> ACCEPT_ANTHROPIC_KEY=<k> artifacts/bin/Hub/Debug/net10.0/jcchub.exe --port 39881
```
