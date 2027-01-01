namespace Api.LLM.QueryServices.Responses;

/// <summary>
/// Responses API QueryService — OpenAI/DeepSeek Responses API 格式(POST /responses)
/// 用 input + instructions 请求,output 数组响应,流式 event SSE(无 [DONE])
/// </summary>
public class ResponsesQueryService : QueryServiceBase {
    /// <summary>构造 Responses API 查询服务。</summary>
    /// <param name="config">供应商配置。</param>
    /// <param name="httpClient">HTTP 客户端。</param>
    /// <param name="logger">日志记录器。</param>
    /// <param name="fs">文件系统。</param>
    /// <param name="resilientExecutor">弹性 HTTP 执行器。</param>
    public ResponsesQueryService(ProviderConfig config, HttpClient? httpClient = null, ILogger? logger = null, IFileSystem? fs = null, ResilientHttpExecutor? resilientExecutor = null)
        : base(config, httpClient, logger, fs, resilientExecutor) {
    }

    /// <summary>非流式:构建 Responses 请求 → 发送 → 转换为 ApiMessage</summary>
    public override async Task<IReadOnlyList<ApiMessage>> GetApiMessageContentsAsync(
        MessageList chatHistory,
        ChatOptions? executionSettings = null,
        IChatClient? kernel = null,
        CancellationToken cancellationToken = default) {
        var request = CreateRequest(chatHistory, executionSettings, stream: false, kernel);
        var response = await SendRequestAsync(request, cancellationToken).ConfigureAwait(false);
        return ConvertToApiMessages(response);
    }

    /// <summary>流式:构建 Responses 请求 → 发送流式 → 解析 event SSE → yield StreamEvent</summary>
    public override async IAsyncEnumerable<StreamEvent> GetStreamEventContentsAsync(
        MessageList chatHistory,
        ChatOptions? executionSettings = null,
        IChatClient? kernel = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default) {
        var request = CreateRequest(chatHistory, executionSettings, stream: true, kernel);
        var modelId = request.Model;

        var json = JsonSerializer.Serialize(request, NativeJsonContext.Default.ResponsesRequest);
        var endpoint = GetChatEndpoint(Config);
        Diag.WriteLine($"[WIRE] Responses 流式请求体字节数={Encoding.UTF8.GetByteCount(json)} | reasoning={request.Reasoning?.Effort ?? "off"} | {endpoint}");

        var response = await SendStreamingResponseAsync(json, endpoint, "LLM.ResponsesStreaming", cancellationToken).ConfigureAwait(false);
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = stream.AsUtf8Reader();

        var state = new ResponsesStreamState();
        await foreach (var evt in ReadPrimaryResponseEventsAsync(reader, modelId, kernel, state, cancellationToken).ConfigureAwait(false)) {
            yield return evt;
        }

        // 两阶段工具加载: 检测到 tool_description_request → 构建第二次请求(含 tool_descriptions)
        if (state.DescRequestContent is null || kernel is null) yield break;
        Logger?.LogDebug("[WIRE] Responses 收到 tool_description_request, 发送第二次请求");
        var secondRequest = CreateSecondResponsesRequestWithDescriptions(request, state.DescRequestContent, kernel);
        var secondJson = JsonSerializer.Serialize(secondRequest, NativeJsonContext.Default.ResponsesRequest);
        var secondEndpoint = GetChatEndpoint(Config);
        var secondResponse = await SendStreamingResponseAsync(secondJson, secondEndpoint, "LLM.ResponsesStreaming2", cancellationToken).ConfigureAwait(false);
        var secondStream = await secondResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var secondReader = secondStream.AsUtf8Reader();
        await foreach (var evt in ReadSecondResponseEventsAsync(secondReader, modelId, cancellationToken).ConfigureAwait(false)) {
            yield return evt;
        }
    }

    private async Task<HttpResponseMessage> SendStreamingResponseAsync(string json, string endpoint, string operation, CancellationToken cancellationToken) {
        var response = await SendWithResilienceAsync(json, endpoint, operation, cancellationToken,
            HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        await response.EnsureSuccessWithBodyAsync(cancellationToken).ConfigureAwait(false);
        ExtractRateLimitHeaders(response);
        return response;
    }

    private async IAsyncEnumerable<StreamEvent> ReadPrimaryResponseEventsAsync(
        StreamReader reader, string modelId, IChatClient? kernel, ResponsesStreamState state,
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        string? line;
        while ((line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)) != null) {
            if (cancellationToken.IsCancellationRequested) yield break;
            if (!TryParseSseLine(line, ref state.CurrentEvent, out var eventJson, logWarning: true)) continue;

            var metadata = new Dictionary<string, JsonElement>();
            switch (state.CurrentEvent) {
                case "response.output_text.delta": {
                    var delta = eventJson.Deserialize(NativeJsonContext.Default.ResponsesDeltaEvent)?.Delta ?? string.Empty;
                    state.DescRequestAccumulator.Append(delta);
                    var accumulated = state.DescRequestAccumulator.ToString();
                    if (kernel != null && IsToolDescriptionRequestComplete(accumulated)) {
                        state.DescRequestContent = accumulated;
                        break;
                    }
                    AttachFirstChunkRateLimitMetadata(metadata, state);
                    yield return new StreamEvent(MessageRole.Assistant, delta, modelId, metadata);
                    break;
                }
                case "response.reasoning_text.delta": {
                    var delta = eventJson.Deserialize(NativeJsonContext.Default.ResponsesDeltaEvent)?.Delta ?? string.Empty;
                    metadata["reasoning_content"] = JsonElementHelper.FromBoolean(true);
                    if (delta.Length > 0) state.ReasoningAccumulator.Append(delta);
                    yield return new StreamEvent(MessageRole.Assistant, delta, modelId, metadata);
                    break;
                }
                case "response.function_call_arguments.delta":
                    AccumulateFunctionCallArguments(eventJson, state.ToolCallAccumulator);
                    break;
                case "response.output_item.added":
                    RegisterFunctionCallItem(eventJson, state.ToolCallAccumulator);
                    break;
                case "response.completed":
                case "response.incomplete": {
                    PopulateCompletedMetadata(metadata, eventJson, state.ToolCallAccumulator, state.ReasoningAccumulator);
                    yield return new StreamEvent(MessageRole.Assistant, string.Empty, modelId, metadata);
                    yield break;
                }
                case "response.failed": {
                    var error = ExtractFailedErrorMessage(eventJson);
                    throw new InvalidOperationException($"Responses API failed: {error}");
                }
            }
            if (state.DescRequestContent is not null) break;
        }
    }

    private async IAsyncEnumerable<StreamEvent> ReadSecondResponseEventsAsync(
        StreamReader reader, string modelId, [EnumeratorCancellation] CancellationToken cancellationToken) {
        var secondAccumulator = new Dictionary<int, (string Id, string Name, StringBuilder Arguments)>();
        string? secondCurrentEvent = null;
        string? sLine;
        while ((sLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)) != null) {
            if (cancellationToken.IsCancellationRequested) yield break;
            if (!TryParseSseLine(sLine, ref secondCurrentEvent, out var sEventJson, logWarning: false)) continue;

            var sMeta = new Dictionary<string, JsonElement>();
            switch (secondCurrentEvent) {
                case "response.output_text.delta": {
                    var sDelta = sEventJson.Deserialize(NativeJsonContext.Default.ResponsesDeltaEvent)?.Delta ?? "";
                    yield return new StreamEvent(MessageRole.Assistant, sDelta, modelId, sMeta);
                    break;
                }
                case "response.reasoning_text.delta": {
                    var sDelta = sEventJson.Deserialize(NativeJsonContext.Default.ResponsesDeltaEvent)?.Delta ?? "";
                    sMeta["reasoning_content"] = JsonElementHelper.FromBoolean(true);
                    yield return new StreamEvent(MessageRole.Assistant, sDelta, modelId, sMeta);
                    break;
                }
                case "response.function_call_arguments.delta":
                    AccumulateFunctionCallArguments(sEventJson, secondAccumulator);
                    break;
                case "response.output_item.added":
                    RegisterFunctionCallItem(sEventJson, secondAccumulator);
                    break;
                case "response.completed":
                case "response.incomplete": {
                    PopulateCompletedMetadata(sMeta, sEventJson, secondAccumulator, null);
                    yield return new StreamEvent(MessageRole.Assistant, string.Empty, modelId, sMeta);
                    yield break;
                }
            }
        }
    }

    private bool TryParseSseLine(string line, ref string? currentEvent, out JsonElement eventJson, bool logWarning) {
        eventJson = default;
        if (line.StartsWith("event: ")) {
            currentEvent = line[7..].Trim();
            return false;
        }
        if (!line.StartsWith("data: ")) return false;
        var data = line[6..];
        if (string.IsNullOrEmpty(data)) return false;
        try {
            eventJson = JsonDocument.Parse(data).RootElement;
        } catch (Exception ex) when (ex is JsonException or FormatException) {
            if (logWarning) Logger?.LogWarning(ex, "Responses API event 反序列化失败, 跳过");
            return false;
        }
        // 事件类型解析: 优先 data 内 type 字段(无 event: 前缀的容错), 回退到 event: 前缀
        if (eventJson.ValueKind != JsonValueKind.Object) return false;
        if (eventJson.TryGetProperty("type", out var eventTypeProp) && eventTypeProp.ValueKind == JsonValueKind.String) {
            currentEvent = eventTypeProp.GetString();
        } else if (currentEvent is null) {
            return false;
        }
        return true;
    }

    private void AttachFirstChunkRateLimitMetadata(Dictionary<string, JsonElement> metadata, ResponsesStreamState state) {
        if (!state.IsFirstChunk) return;
        state.IsFirstChunk = false;
        var rateLimitHeaders = GetLastRateLimitHeaders();
        if (rateLimitHeaders != null) {
            foreach (var kvp in rateLimitHeaders)
                metadata[$"ratelimit_{kvp.Key}"] = JsonElementHelper.FromString(kvp.Value);
        }
    }

    private static void AccumulateFunctionCallArguments(
        JsonElement eventJson, Dictionary<int, (string Id, string Name, StringBuilder Arguments)> accumulator) {
        var argsDelta = eventJson.Deserialize(NativeJsonContext.Default.ResponsesFunctionCallArgsDeltaEvent);
        if (argsDelta?.ItemId is null) return;
        var idx = GetItemIdIndex(argsDelta.ItemId);
        if (accumulator.TryGetValue(idx, out var existing))
            existing.Arguments.Append(argsDelta.Delta ?? string.Empty);
    }

    private void RegisterFunctionCallItem(
        JsonElement eventJson, Dictionary<int, (string Id, string Name, StringBuilder Arguments)> accumulator) {
        if (!eventJson.TryGetProperty("item", out var itemProp) || !itemProp.TryGetProperty("type", out var typeProp)) return;
        if (typeProp.GetString() != "function_call") return;
        var (callId, name, idx) = ParseFunctionCallItem(itemProp);
        accumulator[idx] = (callId, name, new StringBuilder());
    }

    private sealed class ResponsesStreamState {
        internal Dictionary<int, (string Id, string Name, StringBuilder Arguments)> ToolCallAccumulator { get; } = new();
        internal StringBuilder ReasoningAccumulator { get; } = new();
        internal StringBuilder DescRequestAccumulator { get; } = new();
        internal bool IsFirstChunk = true;
        internal string? CurrentEvent;
        internal string? DescRequestContent;
    }

    #region SSE 事件解析辅助 — 纯函数,供确定性测试

    /// <summary>检测累积文本是否为完整的 tool_description_request JSON</summary>
    internal static bool IsToolDescriptionRequestComplete(string accumulated) {
        return accumulated.Contains("tool_description_request") && accumulated.TrimEnd().EndsWith('}');
    }

    /// <summary>计算 SSE item_id 的累积器索引(非负哈希)</summary>
    internal static int GetItemIdIndex(string itemId) {
        return itemId.GetHashCode() & 0x7FFFFFFF;
    }

    /// <summary>解析 response.output_item.added 中 function_call item 的 call_id/name/idx</summary>
    internal static (string CallId, string Name, int Idx) ParseFunctionCallItem(JsonElement itemProp) {
        var item = itemProp.Deserialize(NativeJsonContext.Default.ResponsesFunctionCallItem);
        var callId = item?.CallId ?? "";
        var name = item?.Name ?? "";
        var idx = GetItemIdIndex(item?.Id ?? "");
        return (callId, name, idx);
    }

    /// <summary>从工具调用累积器构建 ToolCallEntry 列表(纯转换)</summary>
    internal static List<ToolCallEntry> BuildToolCallEntriesFromAccumulator(
        Dictionary<int, (string Id, string Name, StringBuilder Arguments)> accumulator) {
        return accumulator
            .Select(kv => new ToolCallEntry { Id = kv.Value.Id, Name = kv.Value.Name, Arguments = kv.Value.Arguments.ToString() })
            .ToList();
    }

    /// <summary>填充 response.completed/response.incomplete 事件的 metadata(usage + tool_calls + reasoning)</summary>
    internal static void PopulateCompletedMetadata(
        Dictionary<string, JsonElement> metadata,
        JsonElement eventJson,
        Dictionary<int, (string Id, string Name, StringBuilder Arguments)> toolCallAccumulator,
        StringBuilder? reasoningAccumulator) {
        var envelope = eventJson.Deserialize(NativeJsonContext.Default.ResponsesEventEnvelope);
        if (envelope?.Response?.Usage is { } usage) {
            var tokenUsage = BuildTokenUsage(usage);
            metadata["FinishReason"] = JsonElementHelper.FromString("stop");
            metadata["Usage"] = JsonElementHelper.FromObject(tokenUsage, NativeJsonContext.Default.TokenUsage);
        }
        if (toolCallAccumulator.Count > 0) {
            var entries = BuildToolCallEntriesFromAccumulator(toolCallAccumulator);
            metadata["AllToolCalls"] = ToolCallEntry.ToToolCallsJson(entries);
            metadata["FinishReason"] = JsonElementHelper.FromString("tool_calls");
        }
        if (reasoningAccumulator is { Length: > 0 }) {
            metadata[MessageMetadataKeyEnumConstants.ReasoningText] = JsonElementHelper.FromString(reasoningAccumulator.ToString());
        }
    }

    /// <summary>提取 response.failed 事件的错误信息(纯提取,不抛异常)</summary>
    internal static string ExtractFailedErrorMessage(JsonElement eventJson) {
        var envelope = eventJson.Deserialize(NativeJsonContext.Default.ResponsesEventEnvelope);
        var error = envelope?.Response?.Error;
        return error is { ValueKind: not JsonValueKind.Undefined } err
            ? err.GetRawText() : "unknown error";
    }

    #endregion

    #region 请求构建

    internal virtual ResponsesRequest CreateRequest(MessageList chatHistory, ChatOptions? settings, bool stream, IChatClient? kernel) {
        var modelId = Config.ModelId;
        if (settings?.FastMode == true && !string.IsNullOrEmpty(settings.FastModelId))
            modelId = settings.FastModelId;

        var inputItems = BuildInputItems(chatHistory, out var instructions);

        var request = new ResponsesRequest {
            Model = modelId,
            Stream = stream,
            Temperature = settings?.Temperature,
            TopP = settings?.TopP,
            MaxOutputTokens = settings?.MaxTokens,
            Instructions = instructions,
            Input = JsonSerializer.SerializeToElement(inputItems, NativeJsonContext.Safe.ListResponsesInputItemDto)
        };

        if (settings?.EffortLevel is not null) {
            request.Reasoning = new ResponsesReasoning { Effort = ChatOptions.EffortToReasoningEffort(settings.EffortLevel.Value) };
        }

        if (settings?.ThinkingEnabled == true) {
            request.Reasoning ??= new ResponsesReasoning { Effort = "high" };
        }

        if (settings?.ReasoningSummary is { } summary && summary != ReasoningSummaryMode.None) {
            request.Reasoning ??= new ResponsesReasoning();
            request.Reasoning.Summary = summary.ToValue();
        }

        if (settings?.Verbosity is not null) {
            request.Text = new ResponsesTextOptions { Verbosity = settings.Verbosity.Value.ToValue() };
        }

        if (settings?.ToolChoice == ToolChoice.AutoInvoke && kernel != null) {
            var tools = BuildBaseTools(kernel);
            if (tools.Count > 0) {
                request.Tools = ToolDiscoveryOrdering.PutToolSearchFirst(tools, t => t.Name);
                request.ToolChoice = "auto";
            }
        }

        return request;
    }

    private List<ResponsesInputItemDto> BuildInputItems(MessageList chatHistory, out string? instructions) {
        instructions = null;
        var inputItems = new List<ResponsesInputItemDto>(chatHistory.Count);

        foreach (var msg in chatHistory) {
            if (msg.Role == MessageRole.System) {
                instructions = string.IsNullOrEmpty(instructions) ? msg.Content : instructions + "\n" + msg.Content;
                continue;
            }

            if (msg.Role == MessageRole.Tool) {
                inputItems.Add(BuildFunctionCallOutput(msg));
                continue;
            }

            if (TryBuildAssistantMetadata(msg) is { } metadataItems) {
                inputItems.AddRange(metadataItems);
                continue;
            }

            var role = ConvertRoleToString(msg.Role);
            var contentType = msg.Role == MessageRole.Assistant ? "output_text" : "input_text";
            inputItems.Add(new ResponsesInputItemDto {
                Type = "message",
                Role = role,
                Content = new List<ResponsesInputContentDto> {
                    new() { Type = contentType, Text = msg.Content ?? string.Empty },
                },
            });
        }

        return inputItems;
    }

    /// <summary>
    /// 构建首轮 tools 字段 —— 唯一来源是 <c>resources/tools/base.yaml</c>（ADR 0157 步骤 8）。
    /// <para>其余工具不再进入协议原生 tools 字段，改由 LLM 用 bash 调 <c>jcc tool tree/find/call</c> 发现。
    /// 参数 schema 取内核元数据、描述取 base.yaml，理由同 <c>OpenAIQueryService.BuildBaseTools</c>。</para>
    /// </summary>
    internal static List<ResponsesTool> BuildBaseTools(IChatClient kernel) {
        var registry = BaseToolRegistry.LoadDefault();
        var mcp = EffectiveTools.IndexById(EffectiveTools.ResolveCurrent().Mcp);
        var tools = new List<ResponsesTool>();
        foreach (var pluginName in kernel.Plugins.GetPluginNames()) {
            if (kernel.Plugins.GetPlugin(pluginName) is IToolGroup group)
                tools.AddRange(CollectBaseTools(group, mcp, registry));
        }
        return tools;
    }

    private static List<ResponsesTool> CollectBaseTools(IToolGroup group, Dictionary<string, EffectiveTool> mcp, BaseToolRegistry registry) {
        var tools = new List<ResponsesTool>();
        foreach (var function in group.Functions) {
            if (!mcp.TryGetValue(function.Name, out var effectiveTool)) continue;   // 未按当前 profile 暴露为 mcp：留给 CLI 发现
            tools.Add(new ResponsesTool {
                Type = "function",
                Name = function.Name,
                Description = EffectiveTools.DescribeForProtocol(effectiveTool, registry),
                Parameters = BuildParameters(function.Parameters)
            });
        }
        return tools;
    }

    /// <summary>
    /// 两阶段工具加载 — 解析 tool_description_request,构建第二次 Responses 请求(含 tool_descriptions)
    /// </summary>
    internal static ResponsesRequest CreateSecondResponsesRequestWithDescriptions(
        ResponsesRequest originalRequest, string descRequestContent, IChatClient kernel) {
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

        var descriptions = new List<ResponsesTool>();
        foreach (var pluginName in kernel.Plugins.GetPluginNames()) {
            var plugin = kernel.Plugins.GetPlugin(pluginName);
            if (plugin is not IToolGroup group)
                continue;
            foreach (var function in group.Functions) {
                if (toolNames.Contains(function.Name)) {
                    descriptions.Add(new ResponsesTool {
                        Type = "function",
                        Name = function.Name,
                        Description = ToolPromptRegistration.GetDetailedDescription(function.Name) ?? function.Description,
                        Parameters = BuildParameters(function.Parameters)
                    });
                }
            }
        }

        return new ResponsesRequest {
            Model = originalRequest.Model,
            Input = originalRequest.Input,
            Instructions = originalRequest.Instructions,
            Stream = originalRequest.Stream,
            Temperature = originalRequest.Temperature,
            TopP = originalRequest.TopP,
            MaxOutputTokens = originalRequest.MaxOutputTokens,
            Tools = originalRequest.Tools,
            ToolChoice = originalRequest.ToolChoice,
            ToolGroups = originalRequest.ToolGroups,
            Reasoning = originalRequest.Reasoning,
            Text = originalRequest.Text,
            ToolDescriptions = descriptions
        };
    }

    internal static JsonElement? BuildParameters(IReadOnlyList<IToolParam> parameters) {
        if (parameters.Count == 0) return null;

        var properties = new Dictionary<string, JsonSchemaPropertyDto>(parameters.Count);
        foreach (var param in parameters) {
            properties[param.Name] = new JsonSchemaPropertyDto {
                Type = MapClrTypeToJsonSchemaType(param.ParameterType),
                Description = string.IsNullOrEmpty(param.Description) ? null : param.Description,
            };
        }

        var required = parameters.Where(p => p.IsRequired).Select(p => p.Name).ToList();
        var schema = new JsonSchemaDto {
            Properties = properties,
            Required = required.Count > 0 ? required : null,
        };

        return JsonSerializer.SerializeToElement(schema, NativeJsonContext.Safe.JsonSchemaDto);
    }

    /// <summary>Tool 结果消息 → function_call_output item DTO</summary>
    internal static ResponsesInputItemDto BuildFunctionCallOutput(ApiMessage msg) {
        var callId = msg.Metadata is not null
            && msg.Metadata.TryGetValue(MessageMetadataKeyEnumConstants.ToolCallId, out var idProp)
            && idProp.ValueKind == JsonValueKind.String
            ? idProp.GetString() ?? string.Empty
            : string.Empty;
        return new ResponsesInputItemDto {
            Type = "function_call_output",
            CallId = callId,
            Output = msg.Content ?? string.Empty,
        };
    }

    /// <summary>Assistant 消息的 reasoning + tool_calls 元数据 → Responses input item DTO 列表。返回 null 表示无元数据</summary>
    internal static List<ResponsesInputItemDto>? TryBuildAssistantMetadata(ApiMessage msg) {
        if (msg.Role != MessageRole.Assistant || msg.Metadata is null) return null;

        var items = new List<ResponsesInputItemDto>();

        if (msg.Metadata.TryGetValue(MessageMetadataKeyEnumConstants.ReasoningText, out var reasoningProp)
            && reasoningProp.ValueKind == JsonValueKind.String) {
            items.Add(new ResponsesInputItemDto {
                Type = "reasoning",
                Content = new List<ResponsesInputContentDto> {
                    new() { Type = "reasoning_text", Text = reasoningProp.GetString() ?? string.Empty },
                },
            });
        }

        if (msg.Metadata.TryGetValue(MessageMetadataKeyEnumConstants.ToolCalls, out var toolCallsProp)
            || msg.Metadata.TryGetValue("AllToolCalls", out toolCallsProp)) {
            if (toolCallsProp.ValueKind == JsonValueKind.Array) {
                foreach (var tc in toolCallsProp.EnumerateArray()) {
                    var tcDto = tc.Deserialize(NativeJsonContext.Default.ToolCallMetadataDto);
                    items.Add(new ResponsesInputItemDto {
                        Type = "function_call",
                        CallId = tcDto?.Id ?? "",
                        Name = tcDto?.Name ?? "",
                        Arguments = tcDto?.Arguments ?? "{}",
                    });
                }
                return items;
            }
        }

        return items.Count > 0 ? items : null;
    }

    #endregion

    #region 请求发送

    private async Task<ResponsesResponse> SendRequestAsync(ResponsesRequest request, CancellationToken cancellationToken) {
        var json = JsonSerializer.Serialize(request, NativeJsonContext.Default.ResponsesRequest);
        var endpoint = GetChatEndpoint(Config);

        Diag.WriteLine($"[WIRE] Responses 非流式请求体字节数={Encoding.UTF8.GetByteCount(json)} | reasoning={request.Reasoning?.Effort ?? "off"} | {endpoint}");

        var response = await SendWithResilienceAsync(json, endpoint, "LLM.Responses", cancellationToken,
            HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

        await response.EnsureSuccessWithBodyAsync(cancellationToken).ConfigureAwait(false);
        ExtractRateLimitHeaders(response);

        var responseJson = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        ResponsesResponse? result;
        try {
            result = RelaxedJsonSerializer.Deserialize(responseJson, NativeJsonContext.Default.ResponsesResponse);
        } catch (Exception ex) when (ex is JsonException or FormatException) {
            var preview = responseJson.Length > 200 ? responseJson[..200] + "..." : responseJson;
            throw new InvalidOperationException($"Failed to deserialize Responses API response: {ex.Message} | Response body: {preview}", ex);
        }

        return result ?? throw new InvalidOperationException("Failed to deserialize Responses API response");
    }

    #endregion

    #region 响应转换

    internal static IReadOnlyList<ApiMessage> ConvertToApiMessages(ResponsesResponse response) {
        var messages = new List<ApiMessage>();
        var metadata = new Dictionary<string, JsonElement> {
            ["Id"] = JsonElementHelper.FromString(response.Id),
            ["FinishReason"] = JsonElementHelper.FromString(response.Status ?? "completed")
        };

        if (response.Usage is not null) {
            var tokenUsage = BuildTokenUsage(response.Usage);
            metadata["Usage"] = JsonElementHelper.FromObject(tokenUsage, NativeJsonContext.Default.TokenUsage);
        }

        var toolCalls = new List<ToolCallEntry>();
        var textContent = new StringBuilder();
        var reasoningContent = new StringBuilder();

        foreach (var item in response.Output) {
            if (item.Type == "reasoning" && item.Content is not null) {
                foreach (var content in item.Content) {
                    if (!string.IsNullOrEmpty(content.Text))
                        reasoningContent.Append(content.Text);
                }
            } else if (item.Type == "message" && item.Content is not null) {
                foreach (var content in item.Content) {
                    if (!string.IsNullOrEmpty(content.Text))
                        textContent.Append(content.Text);
                }
            } else if (item.Type == "function_call") {
                toolCalls.Add(new ToolCallEntry {
                    Id = item.CallId ?? "",
                    Name = item.Name ?? "",
                    Arguments = item.Arguments ?? ""
                });
            }
        }

        if (reasoningContent.Length > 0) {
            metadata[MessageMetadataKeyEnumConstants.ReasoningText] = JsonElementHelper.FromString(reasoningContent.ToString());
        }

        if (toolCalls.Count > 0) {
            metadata["AllToolCalls"] = ToolCallEntry.ToToolCallsJson(toolCalls);
            metadata["FinishReason"] = JsonElementHelper.FromString("tool_calls");
            messages.Add(new ApiMessage(MessageRole.Assistant, null, metadata));
        } else {
            messages.Add(new ApiMessage(MessageRole.Assistant, textContent.ToString(), metadata));
        }

        return messages;
    }

    internal static TokenUsage BuildTokenUsage(ResponsesUsage usage) {
        return new TokenUsage {
            PromptTokens = usage.InputTokens,
            CompletionTokens = usage.OutputTokens,
            CacheReadInputTokens = usage.InputTokensDetails?.CachedTokens ?? 0,
            CacheCreationInputTokens = 0
        };
    }

    internal static TokenUsage BuildTokenUsage(JsonElement usageJson) {
        var inputTokens = usageJson.TryGetProperty("input_tokens", out var itProp) ? itProp.GetInt32() : 0;
        var outputTokens = usageJson.TryGetProperty("output_tokens", out var otProp) ? otProp.GetInt32() : 0;
        var cachedTokens = 0;
        if (usageJson.TryGetProperty("input_tokens_details", out var itdProp) && itdProp.TryGetProperty("cached_tokens", out var ctProp))
            cachedTokens = ctProp.GetInt32();

        return new TokenUsage {
            PromptTokens = inputTokens,
            CompletionTokens = outputTokens,
            CacheReadInputTokens = cachedTokens,
            CacheCreationInputTokens = 0
        };
    }

    #endregion
}
