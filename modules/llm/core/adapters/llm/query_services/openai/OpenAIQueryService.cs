namespace Api.LLM.QueryServices.OpenAI;


/// <summary>
/// OpenAI 协议 QueryService 实现 — 覆盖 OpenAI 兼容协议（chat/completions 端点 + Bearer Token）
/// Azure / Agnes 等 OpenAI 兼容供应商可继承本类，覆写 URL/端点/认证差异部分
/// 注：URL/端点/认证差异已通过 IProviderDefinition 多态在基类处理，本类仅实现协议请求/响应
/// </summary>
public class OpenAIQueryService : QueryServiceBase {
    private static readonly OpenAICacheProtocol CacheProtocol = new();

    /// <summary>构造 OpenAI 查询服务。</summary>
    /// <param name="config">供应商配置。</param>
    /// <param name="httpClient">HTTP 客户端。</param>
    /// <param name="logger">日志记录器。</param>
    /// <param name="fs">文件系统。</param>
    /// <param name="resilientExecutor">弹性 HTTP 执行器。</param>
    public OpenAIQueryService(ProviderConfig config, HttpClient? httpClient = null, ILogger? logger = null, IFileSystem? fs = null, ResilientHttpExecutor? resilientExecutor = null)
        : base(config, httpClient, logger, fs, resilientExecutor) {
    }

    /// <summary>非流式：构建 OpenAI 请求 → 发送 → 转换为 ApiMessage</summary>
    public override async Task<IReadOnlyList<ApiMessage>> GetApiMessageContentsAsync(
        MessageList chatHistory,
        ChatOptions? executionSettings = null,
        IChatClient? kernel = null,
        CancellationToken cancellationToken = default) {
        Logger?.LogDebug("[WIRE {CallId}] 非流式请求入口 | 消息数={MsgCount}", CallTrace.CurrentId, chatHistory.Count);
        var request = CreateRequest(chatHistory, executionSettings, stream: false, kernel);
        var response = await SendRequestAsync(request, cancellationToken).ConfigureAwait(false);
        Logger?.LogDebug("[WIRE {CallId}] 非流式响应 | choices={ChoiceCount}", CallTrace.CurrentId, response.Choices.Count);

        // 两阶段工具加载: 非流式检测 tool_description_request → 发送第二次请求
        var firstContent = response.Choices.FirstOrDefault()?.Message?.Content?.Text ?? string.Empty;
        if (kernel != null && firstContent.Contains("tool_description_request")) {
            Logger?.LogDebug("[WIRE {CallId}] 非流式收到 tool_description_request, 发送第二次请求", CallTrace.CurrentId);
            var secondRequest = CreateSecondRequestWithDescriptions(request, firstContent, kernel);
            var secondResponse = await SendRequestAsync(secondRequest, cancellationToken).ConfigureAwait(false);
            return secondResponse.Choices.Select(c => ConvertToApiMessage(c, secondResponse.Usage)).ToList();
        }

        return response.Choices.Select(c => ConvertToApiMessage(c, response.Usage)).ToList();
    }

    /// <summary>处理流式 tool_call delta — 累积到 toolCallAccumulator，支持 Index 缺失/Id 匹配/Name 更新</summary>
    internal static void ProcessToolCallDelta(OpenAIToolCall tc, ToolCallAccumulator toolCallAccumulator) {
        toolCallAccumulator.AddDelta(tc);
    }

    /// <summary>流式：构建 OpenAI 请求 → 发送流式 → 累积工具调用 → yield StreamEvent</summary>
    public override async IAsyncEnumerable<StreamEvent> GetStreamEventContentsAsync(
        MessageList chatHistory,
        ChatOptions? executionSettings = null,
        IChatClient? kernel = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default) {
        Logger?.LogDebug("[WIRE {CallId}] 流式请求入口 | 消息数={MsgCount}", CallTrace.CurrentId, chatHistory.Count);
        var request = CreateRequest(chatHistory, executionSettings, stream: true, kernel);
        var responseStream = SendStreamingRequestAsync(request, cancellationToken);
        var state = new OpenAIStreamState();

        await foreach (var chunk in responseStream) {
            // 最终 usage chunk: choices 为空但包含 usage 字段
            if (chunk.Choices.Count == 0) {
                if (chunk.Usage is null) continue;
                yield return BuildUsageOnlyStreamEvent(chunk, state.LastFinishReason);
                continue;
            }

            var choice = chunk.Choices[0];
            var content = choice.Delta?.Content?.Text ?? string.Empty;
            var role = ConvertRole(choice.Delta?.Role);

            // 两阶段工具加载: 检测 tool_description_request → 构建工具描述 → 发送第二次请求
            if (!string.IsNullOrEmpty(content))
                state.DescRequestAccumulator.Append(content);
            var accumulatedContent = state.DescRequestAccumulator.ToString();
            if (kernel != null && accumulatedContent.Contains("tool_description_request") && accumulatedContent.TrimEnd().EndsWith('}')) {
                Logger?.LogDebug("[WIRE {CallId}] 收到 tool_description_request, 发送第二次请求", CallTrace.CurrentId);
                var secondRequest = CreateSecondRequestWithDescriptions(request, accumulatedContent, kernel);
                var secondStream = SendStreamingRequestAsync(secondRequest, cancellationToken);
                await foreach (var evt in StreamSecondResponseAsync(secondStream).ConfigureAwait(false)) {
                    yield return evt;
                }
                yield break;
            }

            yield return BuildChoiceStreamEvent(chunk, choice, content, role, state);
        }
    }

    private StreamEvent BuildUsageOnlyStreamEvent(OpenAIChatChunk chunk, string lastFinishReason) {
        var tokenUsage = chunk.Usage is { } usage ? BuildTokenUsage(usage) : new TokenUsage();
        var usageMetadata = new Dictionary<string, JsonElement> {
            ["Id"] = JsonElementHelper.FromString(chunk.Id),
            ["FinishReason"] = JsonElementHelper.FromString(lastFinishReason),
            ["Created"] = JsonElementHelper.FromInt64(chunk.Created),
            ["Usage"] = JsonElementHelper.FromObject(tokenUsage, NativeJsonContext.Default.TokenUsage)
        };
        return new StreamEvent(MessageRole.Assistant, string.Empty, chunk.Model, usageMetadata, chunk.RawJson);
    }

    private StreamEvent BuildChoiceStreamEvent(
        OpenAIChatChunk chunk, OpenAIChoice choice, string content, MessageRole role, OpenAIStreamState state) {
        if (choice.Delta?.ToolCalls != null) {
            foreach (var tc in choice.Delta.ToolCalls)
                ProcessToolCallDelta(tc, state.ToolCallAccumulator);
        }
        var metadata = new Dictionary<string, JsonElement> {
            ["Id"] = JsonElementHelper.FromString(chunk.Id),
            ["FinishReason"] = JsonElementHelper.FromString(choice.FinishReason),
            ["Created"] = JsonElementHelper.FromInt64(chunk.Created)
        };
        // 部分供应商(如 DeepSeek)可能在中间 chunk 也带 usage — 合并到 metadata
        if (chunk.Usage is not null) {
            var tokenUsage = BuildTokenUsage(chunk.Usage);
            metadata["Usage"] = JsonElementHelper.FromObject(tokenUsage, NativeJsonContext.Default.TokenUsage);
        }
        if (choice.Delta?.ReasoningContent != null) {
            metadata["reasoning_content"] = JsonElementHelper.FromBoolean(true);
        }
        if (!string.IsNullOrEmpty(choice.FinishReason))
            state.LastFinishReason = choice.FinishReason;

        var isToolCallFinish = choice.FinishReason is OpenAIFinishReasonEnumConstants.ToolCalls
            or OpenAIFinishReasonEnumConstants.Length
            or OpenAIFinishReasonEnumConstants.ContentFilter;
        if (isToolCallFinish && state.ToolCallAccumulator.Count > 0) {
            metadata["AllToolCalls"] = BuildAllToolCallsElement(state.ToolCallAccumulator);
            state.ToolCallAccumulator.Clear();
        }
        var streamContent = choice.Delta?.ReasoningContent ?? content;
        if (state.IsFirstChunk) {
            state.IsFirstChunk = false;
            AppendRateLimitHeaders(metadata);
        }
        return new StreamEvent(role, streamContent, chunk.Model, metadata, chunk.RawJson);
    }

    private async IAsyncEnumerable<StreamEvent> StreamSecondResponseAsync(IAsyncEnumerable<OpenAIChatChunk> secondStream) {
        var secondState = new OpenAIStreamState();
        await foreach (var sc in secondStream) {
            if (sc.Choices.Count == 0 && sc.Usage is null) continue;
            if (sc.Choices.Count == 0) {
                yield return BuildUsageOnlyStreamEvent(sc, secondState.LastFinishReason);
                continue;
            }
            var sc2 = sc.Choices[0];
            var scContent = sc2.Delta?.Content?.Text ?? string.Empty;
            var scRole = ConvertRole(sc2.Delta?.Role);
            yield return BuildChoiceStreamEvent(sc, sc2, scContent, scRole, secondState);
        }

        if (secondState.ToolCallAccumulator.Count > 0) {
            var flushMeta = new Dictionary<string, JsonElement> {
                ["Id"] = JsonElementHelper.FromString("flush2"),
                ["FinishReason"] = JsonElementHelper.FromString(secondState.LastFinishReason),
                ["Created"] = JsonElementHelper.FromInt64(0),
                ["AllToolCalls"] = BuildAllToolCallsElement(secondState.ToolCallAccumulator)
            };
            yield return new StreamEvent(MessageRole.Assistant, null, null, flushMeta, null);
        }
    }

    private static JsonElement BuildAllToolCallsElement(ToolCallAccumulator accumulator) {
        var entries = accumulator
            .OrderedEntries()
            .Select(kv => new ToolCallEntry { Id = kv.Value.Id, Name = kv.Value.Name, Arguments = kv.Value.Arguments.ToString() })
            .ToList();
        return ToolCallEntry.ToToolCallsJson(entries);
    }

    private sealed class OpenAIStreamState {
        internal ToolCallAccumulator ToolCallAccumulator { get; } = new();
        internal StringBuilder DescRequestAccumulator { get; } = new();
        internal string LastFinishReason { get; set; } = OpenAIFinishReasonEnumConstants.Stop;
        internal bool IsFirstChunk { get; set; } = true;
    }

    #region 请求构建

    internal virtual OpenAIChatRequest CreateRequest(MessageList chatHistory, ChatOptions? settings, bool stream, IChatClient? kernel) {
        var messages = chatHistory.Select(ConvertToOpenAIMessage).ToList();

        var modelId = Config.ModelId;
        if (settings?.FastMode == true && !string.IsNullOrEmpty(settings.FastModelId))
            modelId = settings.FastModelId;

        var request = new OpenAIChatRequest {
            Model = modelId,
            Messages = messages,
            Stream = stream,
            Temperature = settings?.Temperature,
            MaxTokens = settings?.MaxTokens,
            TopP = settings?.TopP,
            FrequencyPenalty = settings?.FrequencyPenalty,
            PresencePenalty = settings?.PresencePenalty,
            PromptCacheKey = settings?.PromptCacheKey
        };

        // 流式请求时显式要求 API 返回 usage(含 cached_tokens) —
        // 真实 OpenAI API 在最后一个 chunk(choices 为空)返回 usage 字段
        if (stream) {
            request.StreamOptions = new OpenAIStreamOptions { IncludeUsage = true };
        }

        if (settings?.EffortLevel is not null) {
            request.ReasoningEffort = ChatOptions.EffortToReasoningEffort(settings.EffortLevel.Value);
        }

        if (settings?.Verbosity is not null) {
            request.Verbosity = settings.Verbosity.Value.ToValue();
        }

        if (settings?.ThinkingEnabled == true) {
            request.Thinking = new OpenAIThinkingOptions { Type = "enabled" };
        }

        if (settings?.ToolChoice == ToolChoice.AutoInvoke && kernel != null) {
            var tools = BuildBaseTools(kernel);
            if (tools.Count > 0) {
                request.Tools = ToolDiscoveryOrdering.PutToolSearchFirst(tools, t => t.Function?.Name);
                request.ToolChoice = "auto";
            }
        }

        return request;
    }

    internal static OpenAIApiMessage ConvertToOpenAIMessage(ApiMessage m) {
        var role = m.Role;
        var content = m.Content;

        var msg = new OpenAIApiMessage {
            Role = ConvertRoleToString(role),
            Content = content
        };

        if (m.Role == MessageRole.Assistant && m.Metadata != null) {
            if (m.Metadata.TryGetValue("ToolCalls", out var toolCallsObj)) {
                msg.ToolCalls = ConvertToOpenAIToolCalls(toolCallsObj) ?? [];
            }
            if (msg.ToolCalls is { Count: > 0 }) {
                msg.Content = null;
            }
        } else if (m.Role == MessageRole.Tool && m.Metadata != null) {
            if (m.Metadata.TryGetValue("ToolCallId", out var toolCallIdObj) &&
                toolCallIdObj.TryGetString(out var toolCallId)) {
                msg.ToolCallId = ToolCallId.From(toolCallId);
            }

            if (m.Metadata.TryGetValue("ToolName", out var toolNameObj) &&
                toolNameObj.TryGetString(out var toolName)) {
                msg.Name = toolName;
            }
        }

        // 多模态内容块 — 对齐 AnthropicQueryService:340，将 Image block 转为 OpenAI image_url content part
        // DeepSeek vision / OpenAI vision 等多模态模型通过 image_url 接收图片
        // tool_calls 消息保持 Content=null，其余角色有 ContentBlocks 时构建 content part 数组
        if (m.ContentBlocks is { Count: > 0 } && msg.ToolCalls is { Count: 0 }) {
            var parts = new List<OpenAIContentPart>();
            if (!string.IsNullOrEmpty(content))
                parts.Add(new OpenAIContentPart { Type = "text", Text = content });

            foreach (var block in m.ContentBlocks) {
                if (block.Type == ToolContentType.Image && !string.IsNullOrEmpty(block.Data) && !string.IsNullOrEmpty(block.MimeType)) {
                    parts.Add(new OpenAIContentPart {
                        Type = "image_url",
                        ImageUrl = new OpenAIImageUrl { Url = $"data:{block.MimeType};base64,{block.Data}" }
                    });
                } else if (block.Type == ToolContentType.Text && !string.IsNullOrEmpty(block.Text)) {
                    parts.Add(new OpenAIContentPart { Type = "text", Text = block.Text });
                }
            }

            if (parts.Count > 0)
                msg.Content = parts;
        }

        return msg;
    }

    /// <summary>
    /// 构建首轮 tools 字段 —— 唯一来源是 <c>resources/tools/base.yaml</c>（ADR 0157 步骤 8）。
    /// <para>其余 540+ 工具不再进入协议原生 tools 字段：它们各自是独立 CLI.exe，由 LLM 用 bash 调
    /// <c>jcc tool tree/find/help/call</c> 逐层发现。这是把 466KB 巨型请求压到 4 个工具的关键开关。</para>
    /// <para>参数 schema 取内核元数据、描述取 base.yaml：前者保证 LLM 看到的必填项与执行期校验一致
    /// （handler 就在内核里，用它的定义不会漂移），后者保证给模型看的文案仍是 YAML 单一数据源。</para>
    /// </summary>
    internal static List<OpenAITool> BuildBaseTools(IChatClient kernel) {
        var registry = BaseToolRegistry.LoadDefault();
        var mcp = EffectiveTools.IndexById(EffectiveTools.ResolveCurrent().Mcp);
        var tools = new List<OpenAITool>();
        foreach (var pluginName in kernel.Plugins.GetPluginNames()) {
            if (kernel.Plugins.GetPlugin(pluginName) is IToolGroup group)
                tools.AddRange(CollectBaseTools(group, mcp, registry));
        }
        return tools;
    }

    private static List<OpenAITool> CollectBaseTools(IToolGroup group, Dictionary<string, EffectiveTool> mcp, BaseToolRegistry registry) {
        var tools = new List<OpenAITool>();
        foreach (var function in group.Functions) {
            if (!mcp.TryGetValue(function.Name, out var effectiveTool)) continue;   // 未按当前 profile 暴露为 mcp：留给 CLI 发现
            tools.Add(new OpenAITool {
                Function = new OpenAIFunctionDefinition {
                    Name = function.Name,
                    Description = EffectiveTools.DescribeForProtocol(effectiveTool, registry),
                    Parameters = BuildParameters(function.Parameters)
                }
            });
        }
        return tools;
    }

    /// <summary>
    /// 两阶段工具加载 — 解析 tool_description_request,构建第二次请求(含 tool_descriptions)
    /// </summary>
    internal static OpenAIChatRequest CreateSecondRequestWithDescriptions(
        OpenAIChatRequest originalRequest, string descRequestContent, IChatClient kernel) {
        HashSet<string> toolNames;
        try {
            using var doc = JsonDocument.Parse(descRequestContent);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException($"Expected JSON Object but got {doc.RootElement.ValueKind}");
            toolNames = doc.RootElement.GetProperty("tools").EnumerateArray()
                .Where(t => t.ValueKind == JsonValueKind.String)
                .Select(t => t.GetString() ?? "")
                .Where(s => !string.IsNullOrEmpty(s))
                .ToHashSet(StringComparer.Ordinal);
        } catch (Exception ex) when (ex is JsonException or InvalidOperationException) {
            var truncLen = Math.Min(descRequestContent.Length, 200);
            if (truncLen > 0 && truncLen < descRequestContent.Length && char.IsLowSurrogate(descRequestContent[truncLen]) && char.IsHighSurrogate(descRequestContent[truncLen - 1]))
                truncLen--;
            throw new InvalidOperationException(
                $"Failed to parse tool_description_request JSON: {ex.Message} | Content: {descRequestContent[..truncLen]}", ex);
        }

        var descriptions = new List<OpenAITool>();
        foreach (var pluginName in kernel.Plugins.GetPluginNames()) {
            var plugin = kernel.Plugins.GetPlugin(pluginName);
            if (plugin is not IToolGroup group)
                continue;
            foreach (var function in group.Functions) {
                if (toolNames.Contains(function.Name)) {
                    descriptions.Add(new OpenAITool {
                        Function = new OpenAIFunctionDefinition {
                            Name = function.Name,
                            Description = ToolPromptRegistration.GetDetailedDescription(function.Name) ?? function.Description,
                            Parameters = BuildParameters(function.Parameters)
                        }
                    });
                }
            }
        }

        return new OpenAIChatRequest {
            Model = originalRequest.Model,
            Messages = originalRequest.Messages,
            Stream = originalRequest.Stream,
            StreamOptions = originalRequest.StreamOptions,
            Temperature = originalRequest.Temperature,
            MaxTokens = originalRequest.MaxTokens,
            TopP = originalRequest.TopP,
            FrequencyPenalty = originalRequest.FrequencyPenalty,
            PresencePenalty = originalRequest.PresencePenalty,
            Tools = originalRequest.Tools,
            ToolChoice = originalRequest.ToolChoice,
            ToolGroups = originalRequest.ToolGroups,
            ReasoningEffort = originalRequest.ReasoningEffort,
            Verbosity = originalRequest.Verbosity,
            Thinking = originalRequest.Thinking,
            ToolDescriptions = descriptions
        };
    }

    internal static OpenAIFunctionParameters BuildParameters(IReadOnlyList<IToolParam> parameters) {
        if (parameters.Count == 0) return new OpenAIFunctionParameters();

        var props = new Dictionary<string, OpenAIParameterProperty>();

        foreach (var param in parameters) {
            props[param.Name] = new OpenAIParameterProperty {
                Type = MapClrTypeToJsonSchemaType(param.ParameterType),
                Description = string.IsNullOrEmpty(param.Description) ? null : param.Description
            };
        }

        var required = parameters.Where(p => p.IsRequired).Select(p => p.Name).ToList();

        return new OpenAIFunctionParameters {
            Properties = props,
            Required = required.Count > 0 ? required : []
        };
    }

    #endregion

    #region 请求发送

    private async Task<OpenAIChatResponse> SendRequestAsync(OpenAIChatRequest request, CancellationToken cancellationToken) {
        var json = JsonSerializer.Serialize(request, NativeJsonContext.Default.OpenAIChatRequest);
        var endpoint = GetChatEndpoint(Config);

        Diag.WriteLine($"[WIRE {CallTrace.CurrentId}] 非流式请求体字节数={Encoding.UTF8.GetByteCount(json)} | tools={request.Tools?.Count ?? 0} | {endpoint}");

        var response = await SendWithResilienceAsync(json, endpoint, "LLM.ChatCompletion", cancellationToken,
            HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

        await response.EnsureSuccessWithBodyAsync(cancellationToken).ConfigureAwait(false);

        ExtractRateLimitHeaders(response);

        var responseJson = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        OpenAIChatResponse? result;
        try {
            result = RelaxedJsonSerializer.Deserialize(responseJson, NativeJsonContext.Default.OpenAIChatResponse);
        } catch (Exception ex) when (ex is JsonException or FormatException) {
            var preview = responseJson.Length > 200 ? responseJson[..200] + "..." : responseJson;
            throw new InvalidOperationException($"Failed to deserialize chat completion response: {ex.Message} | Response body: {preview}", ex);
        }

        if (result == null) {
            throw new InvalidOperationException("Failed to deserialize chat completion response");
        }

        return result;
    }

    private async IAsyncEnumerable<OpenAIChatChunk> SendStreamingRequestAsync(
        OpenAIChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        var json = JsonSerializer.Serialize(request, NativeJsonContext.Default.OpenAIChatRequest);
        var endpoint = GetChatEndpoint(Config);

        Diag.WriteLine($"[WIRE {CallTrace.CurrentId}] 流式请求体字节数={Encoding.UTF8.GetByteCount(json)} | tools={request.Tools?.Count ?? 0} | {endpoint}");

        var response = await SendWithResilienceAsync(json, endpoint, "LLM.StreamingChatCompletion", cancellationToken,
            HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

        await response.EnsureSuccessWithBodyAsync(cancellationToken).ConfigureAwait(false);

        ExtractRateLimitHeaders(response);
        Logger?.LogDebug("[WIRE {CallId}] POST {Endpoint} → {StatusCode}", CallTrace.CurrentId, endpoint, response.StatusCode);

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = stream.AsUtf8Reader();

        var chunkCount = 0;
        var contentChunks = 0;
        var toolCallChunks = 0;

        // SSE 逐行读取空闲超时 — 对齐 PipeQueryService（run #858 回归：流卡死导致无限挂死）
        // HttpClient.Timeout 只覆盖到响应头，ReadAsStreamAsync 之后的流读取无兜底，
        // 每行读取独立计时，行间有数据的正常慢流不会误杀，行间静默超过上限才快速失败。
        using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var idleTimeout = TimeSpan.FromMilliseconds(Math.Max(StreamIdleTimeoutMs, FeatureFlagCatalog.GetInt("OpenAIQueryService.MinStreamIdleTimeoutMs")));

        string? line;
        while (true) {
            line = await ReadSseLineAsync(reader, idleCts, idleTimeout, cancellationToken).ConfigureAwait(false);

            if (line == null) {
                Diag.WriteLine($"[WIRE {CallTrace.CurrentId}] 流异常结束(无[DONE]) | chunks={chunkCount}, content={contentChunks}, toolCalls={toolCallChunks}");
                yield break;
            }
            if (cancellationToken.IsCancellationRequested) yield break;
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (!line.StartsWith("data: ")) continue;

            var data = line[6..];
            if (data.TrimEnd() == "[DONE]") {
                Diag.WriteLine($"[WIRE {CallTrace.CurrentId}] 流结束 | chunks={chunkCount}, content={contentChunks}, toolCalls={toolCallChunks}");
                yield break;
            }

            var chunk = ParseSseChunk(data);
            if (chunk == null) continue;
            chunkCount++;
            chunk.RawJson = data;
            if (chunk.Choices.Count > 0) {
                var choice = chunk.Choices[0];
                if (!string.IsNullOrEmpty(choice.Delta?.Content?.Text)) contentChunks++;
                if (choice.Delta?.ToolCalls != null && choice.Delta.ToolCalls.Count > 0) toolCallChunks++;
            }
            yield return chunk;
        }
    }

    private static async Task<string?> ReadSseLineAsync(
        StreamReader reader,
        CancellationTokenSource idleCts,
        TimeSpan idleTimeout,
        CancellationToken cancellationToken) {
        idleCts.CancelAfter(idleTimeout);
        try {
            return await reader.ReadLineAsync(idleCts.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            throw new TimeoutException(
                $"SSE 流式响应超过 {idleTimeout.TotalSeconds:F0}s 无新数据。" +
                "触发点：OpenAIQueryService.SendStreamingRequestAsync 逐行读取空闲超时。" +
                "处理指引：检查对端服务是否仍在推送流；对端正常但响应慢时增大 StreamIdleTimeoutMs。");
        }
    }

    private OpenAIChatChunk? ParseSseChunk(string data) {
        OpenAIChatChunk? chunk;
        try {
            chunk = RelaxedJsonSerializer.Deserialize(data, NativeJsonContext.Default.OpenAIChatChunk);
        } catch (Exception ex) when (ex is JsonException or FormatException) {
            Logger?.LogWarning(ex, "[WIRE {CallId}] chunk 反序列化失败, 跳过", CallTrace.CurrentId);
            return null;
        }

        if (chunk == null) {
            Logger?.LogWarning("[WIRE {CallId}] chunk 反序列化为 null, data={Data}", CallTrace.CurrentId, data);
        }
        return chunk;
    }

    internal static ApiMessage ConvertToApiMessage(OpenAIChoice choice, OpenAIUsage? usage) {
        var metadata = new Dictionary<string, JsonElement> { ["FinishReason"] = JsonElementHelper.FromString(choice.FinishReason) };

        if (usage != null) {
            var tokenUsage = BuildTokenUsage(usage);

            metadata["Usage"] = JsonElementHelper.FromObject(tokenUsage, NativeJsonContext.Default.TokenUsage);
        }

        if (choice.Message.ReasoningContent != null) {
            metadata["reasoning_content"] = JsonElementHelper.FromString(choice.Message.ReasoningContent);
        }

        if (choice.Message.ToolCalls is { Count: > 0 }) {
            metadata["ToolCalls"] = JsonElementHelper.FromObject(choice.Message.ToolCalls, NativeJsonContext.Default.ListOpenAIToolCall);
            var entries = choice.Message.ToolCalls.Select(tc => new ToolCallEntry {
                Id = tc.Id,
                Name = tc.Function?.Name ?? "",
                Arguments = tc.Function?.Arguments ?? "{}"
            }).ToList();
            metadata["AllToolCalls"] = ToolCallEntry.ToToolCallsJson(entries);
        }

        return new ApiMessage(
            ConvertRole(choice.Message.Role),
            choice.Message.Content?.Text,
            metadata);
    }

    #endregion

    private static TokenUsage BuildTokenUsage(OpenAIUsage usage) {
        return CacheProtocol.MapUsage(usage);
    }

    /// <summary>将最近一次响应的 RateLimit header 写入 metadata(ratelimit_ 前缀)</summary>
    private void AppendRateLimitHeaders(Dictionary<string, JsonElement> meta) {
        var headers = GetLastRateLimitHeaders();
        if (headers == null) return;
        foreach (var kvp in headers)
            meta[$"ratelimit_{kvp.Key}"] = JsonElementHelper.FromString(kvp.Value);
    }
}

/// <summary>
/// 流式 tool_call 累加器 — 按 index 分槽存参数片段，并维护 tool_call id → index 映射，
/// 使 Id 匹配为 O(1)（并行多工具调用时不再每个 delta 扫全部槽）。
/// </summary>
internal sealed class ToolCallAccumulator {
    private readonly Dictionary<int, (string Id, string Name, StringBuilder Arguments)> _slots = new();
    private readonly Dictionary<string, int> _slotById = new(StringComparer.Ordinal);

    /// <summary>当前已累积的工具调用槽数。</summary>
    public int Count => _slots.Count;

    /// <summary>按 index 升序返回各槽内容。</summary>
    public IEnumerable<KeyValuePair<int, (string Id, string Name, StringBuilder Arguments)>> OrderedEntries() =>
        _slots.OrderBy(kv => kv.Key);

    /// <summary>清空所有槽与 Id 映射。</summary>
    public void Clear() {
        _slots.Clear();
        _slotById.Clear();
    }

    /// <summary>处理单个 tool_call delta — 支持 Index 缺失、按 Id 回归已有槽、Name 更新与参数拼接。</summary>
    public void AddDelta(OpenAIToolCall tc) {
        var idx = tc.Index ?? 0;

        if (!string.IsNullOrEmpty(tc.Id) && _slotById.TryGetValue(tc.Id, out var knownIdx)) {
            idx = knownIdx;
        }

        if (!string.IsNullOrEmpty(tc.Id) || !_slots.ContainsKey(idx)) {
            var effectiveId = string.IsNullOrEmpty(tc.Id) ? $"call_{Guid.NewGuid():N}"[..20] : tc.Id;
            if (_slots.TryGetValue(idx, out var replaced) && !string.Equals(replaced.Id, effectiveId, StringComparison.Ordinal)) {
                _slotById.Remove(replaced.Id);
            }
            _slots[idx] = (effectiveId, tc.Function?.Name ?? "", new StringBuilder());
            _slotById[effectiveId] = idx;
        } else if (!string.IsNullOrEmpty(tc.Function?.Name) && _slots.TryGetValue(idx, out var existingName)) {
            _slots[idx] = (existingName.Id, tc.Function.Name, existingName.Arguments);
        }

        if (tc.Function?.Arguments != null && _slots.TryGetValue(idx, out var existing)) {
            existing.Arguments.Append(tc.Function.Arguments);
        }
    }
}
