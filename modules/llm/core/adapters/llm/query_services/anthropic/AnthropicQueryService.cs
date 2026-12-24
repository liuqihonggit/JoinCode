namespace Api.LLM.QueryServices.Anthropic;


/// <summary>
/// Anthropic 协议 QueryService 实现 — 完全独立的协议（v1/messages 端点 + x-api-key Header + content blocks）
/// 不复用 OpenAI 协议路径，仅继承基类的协议无关基础设施（HttpClient / 速率限制 / 角色转换）
/// </summary>
public sealed partial class AnthropicQueryService : QueryServiceBase {
    private static readonly AnthropicCacheProtocol CacheProtocol = new();

    /// <summary>构造 AnthropicQueryService。</summary>
    /// <param name="config">供应商配置。</param>
    /// <param name="httpClient">HTTP 客户端。</param>
    /// <param name="logger">日志器。</param>
    /// <param name="fs">文件系统抽象。</param>
    /// <param name="resilientExecutor">弹性 HTTP 执行器。</param>
    public AnthropicQueryService(ProviderConfig config, HttpClient? httpClient = null, ILogger? logger = null, IFileSystem? fs = null, ResilientHttpExecutor? resilientExecutor = null)
        : base(config, httpClient, logger, fs, resilientExecutor) {
    }

    /// <summary>非流式：构建 Anthropic 请求 → 发送 → 转换为 ApiMessage</summary>
    public override async Task<IReadOnlyList<ApiMessage>> GetApiMessageContentsAsync(
        MessageList chatHistory,
        ChatOptions? executionSettings = null,
        IChatClient? kernel = null,
        CancellationToken cancellationToken = default) {
        var request = await CreateAnthropicRequest(chatHistory, executionSettings, stream: false, kernel).ConfigureAwait(false);
        var response = await SendAnthropicRequestAsync(request, cancellationToken).ConfigureAwait(false);

        // 两阶段工具加载: 非流式检测 tool_description_request → 发送第二次请求
        var firstContent = response.Content.FirstOrDefault(c => c.Type == AnthropicContentBlockType.Text)?.Text ?? string.Empty;
        if (kernel != null && firstContent.Contains("tool_description_request")) {
            Logger?.LogDebug("[WIRE] Anthropic 非流式收到 tool_description_request, 发送第二次请求");
            var secondRequest = CreateSecondAnthropicRequestWithDescriptions(request, firstContent, kernel);
            var secondResponse = await SendAnthropicRequestAsync(secondRequest, cancellationToken).ConfigureAwait(false);
            return ConvertAnthropicResponseToApiMessages(secondResponse);
        }

        return ConvertAnthropicResponseToApiMessages(response);
    }

    /// <summary>流式：构建 Anthropic 请求 → 发送流式 → 解析 content block deltas → yield StreamEvent</summary>
    public override async IAsyncEnumerable<StreamEvent> GetStreamEventContentsAsync(
        MessageList chatHistory,
        ChatOptions? executionSettings = null,
        IChatClient? kernel = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default) {
        var request = await CreateAnthropicRequest(chatHistory, executionSettings, stream: true, kernel).ConfigureAwait(false);
        var isFirstChunk = true;
        await foreach (var msg in SendAnthropicStreamingRequestAsync(request, kernel, cancellationToken).ConfigureAwait(false)) {
            if (isFirstChunk) {
                isFirstChunk = false;
                var enrichedMsg = EnrichWithRateLimitMetadata(msg);
                yield return enrichedMsg ?? msg;
                continue;
            }
            yield return msg;
        }
    }
    #region 请求发送


    private async Task<AnthropicMessagesResponse> SendAnthropicRequestAsync(
        AnthropicMessagesRequest request,
        CancellationToken cancellationToken) {
        var json = JsonSerializer.Serialize(request, AnthropicJsonContext.Default.AnthropicMessagesRequest);
        var endpoint = GetChatEndpoint(Config);

        Logger?.LogDebug("[WIRE] Anthropic 非流式请求体字节数={Bytes} | tools={ToolCount} | tool_groups={GroupCount}",
            Encoding.UTF8.GetByteCount(json), request.Tools?.Count ?? 0, request.ToolGroups?.Count ?? 0);

        var response = await SendWithResilienceAsync(json, endpoint, "LLM.Anthropic.ChatCompletion", cancellationToken,
            HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

        await response.EnsureSuccessWithBodyAsync(cancellationToken).ConfigureAwait(false);

        ExtractRateLimitHeaders(response);

        var responseJson = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        AnthropicMessagesResponse? result;
        try {
            result = RelaxedJsonSerializer.Deserialize(responseJson, AnthropicJsonContext.Default.AnthropicMessagesResponse);
        } catch (JsonException ex) {
            var preview = responseJson.Length > 200 ? responseJson[..200] + "..." : responseJson;
            throw new InvalidOperationException($"Failed to deserialize Anthropic messages response: {ex.Message} | Response body: {preview}", ex);
        }

        if (result == null) {
            throw new InvalidOperationException("Failed to deserialize Anthropic messages response");
        }

        return result;
    }

    internal static IReadOnlyList<ApiMessage> ConvertAnthropicResponseToApiMessages(AnthropicMessagesResponse response) {
        var textParts = new StringBuilder();
        var thinkingParts = new StringBuilder();
        var toolUseBlocks = new List<(string Id, string Name, string Input)>();
        var webSearchResults = new List<string>();
        var redactedThinking = ProcessContentBlocks(
            response, textParts, thinkingParts, toolUseBlocks, webSearchResults);

        var metadata = new Dictionary<string, JsonElement> {
            ["Id"] = JsonElementHelper.FromString(response.Id),
            ["FinishReason"] = JsonElementHelper.FromString(response.StopReason?.ToValue()),
            ["Model"] = JsonElementHelper.FromString(response.Model)
        };

        if (thinkingParts.Length > 0) {
            metadata["thinking_content"] = JsonElementHelper.FromString(thinkingParts.ToString());
        }

        if (redactedThinking) {
            // 无 CoT 文本时 thinking_content 用布尔占位（下游只 ContainsKey 判定思考类）
            if (thinkingParts.Length == 0) {
                metadata["thinking_content"] = JsonElementHelper.FromBoolean(true);
            }

            metadata["thinking_redacted"] = JsonElementHelper.FromBoolean(true);
        }

        if (webSearchResults.Count > 0) {
            metadata["web_search_results"] = JsonElementHelper.FromString($"[{string.Join(",", webSearchResults)}]");
        }

        if (response.Usage != null) {
            var tokenUsage = BuildTokenUsage(response.Usage);

            metadata["Usage"] = JsonElementHelper.FromObject(tokenUsage, NativeJsonContext.Default.TokenUsage);
        }

        if (toolUseBlocks.Count > 0) {
            AddToolCallMetadata(metadata, toolUseBlocks);
        }

        var chatContent = textParts.Length > 0 ? textParts.ToString() : null;
        return new List<ApiMessage> { new(MessageRole.Assistant, chatContent, metadata) };
    }

    private static bool ProcessContentBlocks(
        AnthropicMessagesResponse response,
        StringBuilder textParts,
        StringBuilder thinkingParts,
        List<(string Id, string Name, string Input)> toolUseBlocks,
        List<string> webSearchResults) {
        var redactedThinking = false;
        foreach (var block in response.Content) {
            switch (block.Type) {
                case AnthropicContentBlockType.Thinking:
                if (block.Thinking != null)
                    thinkingParts.Append(block.Thinking);
                break;
                case AnthropicContentBlockType.RedactedThinking:
                // TASK069 #18 — 服务端脱敏思考块（无文本），标记下游渲染存根
                redactedThinking = true;
                break;
                case AnthropicContentBlockType.Text:
                textParts.Append(block.Text);
                break;
                case AnthropicContentBlockType.ToolUse:
                var inputJson = block.Input switch {
                    JsonElement je => je.GetRawText(),
                    _ => "{}"
                };
                toolUseBlocks.Add((block.Id ?? "", block.Name ?? "", inputJson));
                break;
                case AnthropicContentBlockType.ServerToolUse:
                break;
                case AnthropicContentBlockType.WebSearchToolResult:
                ProcessWebSearchToolResult(block, textParts, webSearchResults);
                break;
            }
        }
        return redactedThinking;
    }

    private static void AddToolCallMetadata(
        Dictionary<string, JsonElement> metadata,
        List<(string Id, string Name, string Input)> toolUseBlocks) {
        var openaiToolCalls = toolUseBlocks.Select((tc, i) => new OpenAIToolCall {
            Index = i,
            Id = tc.Id,
            Type = "function",
            Function = new OpenAIToolCallFunction {
                Name = tc.Name,
                Arguments = tc.Input
            }
        }).ToList();
        metadata["ToolCalls"] = JsonElementHelper.FromObject(openaiToolCalls, NativeJsonContext.Default.ListOpenAIToolCall);

        var entries = toolUseBlocks.Select(tc => new ToolCallEntry {
            Id = tc.Id,
            Name = tc.Name,
            Arguments = tc.Input
        }).ToList();
        metadata["AllToolCalls"] = ToolCallEntry.ToToolCallsJson(entries);
    }

    private async IAsyncEnumerable<StreamEvent> SendAnthropicStreamingRequestAsync(
        AnthropicMessagesRequest request,
        IChatClient? kernel,
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        var descRequest = new ToolDescriptionRequestState();
        await foreach (var msg in StreamAnthropicOnceAsync(request, kernel, descRequest, cancellationToken).ConfigureAwait(false)) {
            yield return msg;
        }

        // 两阶段工具加载: 检测到 tool_description_request → 构建第二次请求(含 tool_descriptions)
        if (descRequest.Content is not null && kernel is not null) {
            Logger?.LogDebug("[WIRE] Anthropic 收到 tool_description_request, 发送第二次请求");
            var secondRequest = CreateSecondAnthropicRequestWithDescriptions(request, descRequest.Content, kernel);
            await foreach (var msg in StreamAnthropicOnceAsync(secondRequest, null, new ToolDescriptionRequestState(), cancellationToken).ConfigureAwait(false)) {
                yield return msg;
            }
        }
    }

    private async IAsyncEnumerable<StreamEvent> StreamAnthropicOnceAsync(
        AnthropicMessagesRequest request,
        IChatClient? kernel,
        ToolDescriptionRequestState descRequest,
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        var json = JsonSerializer.Serialize(request, AnthropicJsonContext.Default.AnthropicMessagesRequest);
        var endpoint = GetChatEndpoint(Config);
        Logger?.LogDebug("[WIRE] Anthropic 流式请求体字节数={Bytes} | tools={ToolCount} | tool_groups={GroupCount}",
            Encoding.UTF8.GetByteCount(json), request.Tools?.Count ?? 0, request.ToolGroups?.Count ?? 0);
        var response = await SendWithResilienceAsync(json, endpoint, "LLM.Anthropic.StreamingChatCompletion", cancellationToken, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        await response.EnsureSuccessWithBodyAsync(cancellationToken).ConfigureAwait(false);
        ExtractRateLimitHeaders(response);
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = stream.AsUtf8Reader();
        var state = new AnthropicStreamState();
        string? line;
        while ((line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)) != null) {
            if (cancellationToken.IsCancellationRequested) yield break;
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.StartsWith("event: ")) continue;
            if (!line.StartsWith("data: ")) continue;
            var data = line[6..];
            AnthropicStreamingEvent? evt;
            try { evt = RelaxedJsonSerializer.Deserialize(data, AnthropicJsonContext.Default.AnthropicStreamingEvent); }
            catch (JsonException) { continue; }
            if (evt == null) continue;
            foreach (var streamEvent in ProcessAnthropicEvent(evt, data, state, kernel)) yield return streamEvent;
            if (state.MessageStopped) yield break;
            if (state.DescRequestContent is not null) break;
        }
        descRequest.Content = state.DescRequestContent;
    }

    private sealed class AnthropicStreamState {
        internal MessageId MessageId = MessageId.Empty;
        internal string ModelName = string.Empty;
        internal readonly Dictionary<int, (string Id, string Name, StringBuilder Arguments)> ToolCallAccumulator = new();
        internal readonly Dictionary<int, (ToolUseId ToolUseId, string? LastQuery, StringBuilder JsonBuilder, int LastExtractionLength)> ServerToolUseTracker = new();
        internal FrozenDictionary<string, JsonElement> TextDeltaMetadata = FrozenDictionary<string, JsonElement>.Empty;
        internal FrozenDictionary<string, JsonElement> ThinkingDeltaMetadata = FrozenDictionary<string, JsonElement>.Empty;
        internal string? DescRequestContent;
        internal readonly StringBuilder DescRequestAccumulator = new();
        internal bool MessageStopped;
    }

    private List<StreamEvent> ProcessAnthropicEvent(AnthropicStreamingEvent evt, string data, AnthropicStreamState state, IChatClient? kernel) {
        switch (evt.Type) {
            case AnthropicStreamingEventType.MessageStart:
                if (evt.Message != null) {
                    state.MessageId = MessageId.From(evt.Message.Id);
                    state.ModelName = evt.Message.Model;
                    (state.TextDeltaMetadata, state.ThinkingDeltaMetadata) = BuildMessageStartMetadata(state.MessageId, state.ModelName);
                }
                return [];
            case AnthropicStreamingEventType.ContentBlockStart:
                return BuildContentBlockStartEvents(evt, data, state);
            case AnthropicStreamingEventType.ContentBlockDelta:
                return BuildContentBlockDeltaEvents(evt, data, state, kernel);
            case AnthropicStreamingEventType.MessageDelta:
                if (evt.Delta?.StopReason != null || evt.Usage != null) {
                    var metadata = BuildMessageDeltaMetadata(state.MessageId, state.ModelName, evt.Delta, evt.Usage, state.ToolCallAccumulator);
                    return [new StreamEvent(MessageRole.Assistant, string.Empty, state.ModelName, metadata, data)];
                }
                return [];
            case AnthropicStreamingEventType.MessageStop:
                state.MessageStopped = true;
                return [];
            default:
                return [];
        }
    }

    private List<StreamEvent> BuildContentBlockStartEvents(AnthropicStreamingEvent evt, string data, AnthropicStreamState state) {
        var events = new List<StreamEvent>();
        if (evt.ContentBlock == null || !evt.Index.HasValue) return events;
        var idx = evt.Index.Value;
        if (evt.ContentBlock.Type == AnthropicContentBlockType.ToolUse) {
            state.ToolCallAccumulator[idx] = (evt.ContentBlock.Id ?? "", evt.ContentBlock.Name ?? "", new StringBuilder());
        } else if (evt.ContentBlock.Type == AnthropicContentBlockType.ServerToolUse) {
            var serverToolUseId = ToolUseId.From(evt.ContentBlock.Id);
            state.ServerToolUseTracker[idx] = (serverToolUseId, null, new StringBuilder(), 0);
            var metadata = BuildServerToolUseStartMetadata(state.MessageId, state.ModelName, serverToolUseId, evt.ContentBlock.Name ?? "");
            events.Add(new StreamEvent(MessageRole.Assistant, string.Empty, state.ModelName, metadata, data));
        } else if (evt.ContentBlock.Type == AnthropicContentBlockType.WebSearchToolResult) {
            var searchMetadata = BuildWebSearchResultMetadata(evt.ContentBlock, state.MessageId, state.ModelName);
            events.Add(new StreamEvent(MessageRole.Assistant, string.Empty, state.ModelName, searchMetadata, data));
        } else if (evt.ContentBlock.Type == AnthropicContentBlockType.RedactedThinking) {
            var redactedMetadata = BuildRedactedThinkingMetadata(state.MessageId, state.ModelName);
            events.Add(new StreamEvent(MessageRole.Assistant, string.Empty, state.ModelName, redactedMetadata, data));
        }
        return events;
    }

    private List<StreamEvent> BuildContentBlockDeltaEvents(AnthropicStreamingEvent evt, string data, AnthropicStreamState state, IChatClient? kernel) {
        var events = new List<StreamEvent>();
        if (evt.Delta == null || !evt.Index.HasValue) return events;
        var idx = evt.Index.Value;
        var delta = evt.Delta;
        if (delta.Type == AnthropicDeltaType.ThinkingDelta && delta.Thinking != null) {
            events.Add(new StreamEvent(MessageRole.Assistant, delta.Thinking, state.ModelName, state.ThinkingDeltaMetadata, data));
        } else if (delta.Type == AnthropicDeltaType.TextDelta && delta.Text != null) {
            state.DescRequestAccumulator.Append(delta.Text);
            var accumulated = state.DescRequestAccumulator.ToString();
            if (kernel != null && IsToolDescriptionRequestComplete(accumulated)) {
                state.DescRequestContent = accumulated;
                return events;
            }
            events.Add(new StreamEvent(MessageRole.Assistant, delta.Text, state.ModelName, state.TextDeltaMetadata, data));
        } else if (delta.Type == AnthropicDeltaType.InputJsonDelta && delta.PartialJson != null) {
            var queryUpdateEvent = TryBuildQueryUpdateStreamEvent(idx, delta, state.ToolCallAccumulator, state.ServerToolUseTracker, state.MessageId, state.ModelName);
            if (queryUpdateEvent is not null) events.Add(queryUpdateEvent);
        }
        return events;
    }

    private sealed class ToolDescriptionRequestState {
        internal string? Content { get; set; }
    }

    #endregion

}


/// <summary>Anthropic WebSearch 搜索结果项 DTO — title/url</summary>
public sealed class AnthropicWebSearchLinkDto {
    /// <summary>获取或设置搜索结果标题。</summary>
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    /// <summary>获取或设置搜索结果链接。</summary>
    [JsonPropertyName("url")]
    public string? Url { get; set; }
}

/// <summary>Anthropic WebSearch 错误响应 DTO — error_code</summary>
public sealed class AnthropicWebSearchErrorDto {
    /// <summary>获取或设置错误码。</summary>
    [JsonPropertyName("error_code")]
    public string? ErrorCode { get; set; }
}