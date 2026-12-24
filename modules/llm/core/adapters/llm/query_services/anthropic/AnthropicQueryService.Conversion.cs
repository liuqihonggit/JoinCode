namespace Api.LLM.QueryServices.Anthropic;

public sealed partial class AnthropicQueryService {
    #region SSE 事件解析辅助 — 纯函数,供确定性测试

    /// <summary>构建 MessageStart 事件的 text/thinking delta metadata(复用于后续 delta 事件)</summary>
    internal static (FrozenDictionary<string, JsonElement> Text, FrozenDictionary<string, JsonElement> Thinking) BuildMessageStartMetadata(MessageId messageId, string modelName) {
        var idElement = JsonElementHelper.FromString(messageId.Value);
        var modelElement = JsonElementHelper.FromString(modelName);
        var text = new Dictionary<string, JsonElement> {
            ["Id"] = idElement,
            ["Model"] = modelElement
        }.ToFrozenDictionary();
        var thinking = new Dictionary<string, JsonElement> {
            ["Id"] = idElement,
            ["Model"] = modelElement,
            ["thinking_content"] = JsonElementHelper.FromBoolean(true)
        }.ToFrozenDictionary();
        return (text, thinking);
    }

    /// <summary>TASK069 #18 — 脱敏思考块 metadata：thinking_content 让下游仍归入思考类，
    /// thinking_redacted 标记无 CoT 文本（UI 渲染存根而非空思考行）。</summary>
    internal static FrozenDictionary<string, JsonElement> BuildRedactedThinkingMetadata(MessageId messageId, string modelName) {
        return new Dictionary<string, JsonElement> {
            ["Id"] = JsonElementHelper.FromString(messageId.Value),
            ["Model"] = JsonElementHelper.FromString(modelName),
            ["thinking_content"] = JsonElementHelper.FromBoolean(true),
            ["thinking_redacted"] = JsonElementHelper.FromBoolean(true)
        }.ToFrozenDictionary();
    }

    /// <summary>构建 ContentBlockStart 中 server_tool_use 块的 metadata</summary>
    internal static Dictionary<string, JsonElement> BuildServerToolUseStartMetadata(MessageId messageId, string modelName, ToolUseId serverToolUseId, string toolName) {
        return new Dictionary<string, JsonElement> {
            ["Id"] = JsonElementHelper.FromString(messageId.Value),
            ["Model"] = JsonElementHelper.FromString(modelName),
            ["server_tool_use"] = JsonElementHelper.FromBoolean(true),
            ["tool_use_id"] = JsonElementHelper.FromString(serverToolUseId.Value),
            ["tool_name"] = JsonElementHelper.FromString(toolName)
        };
    }

    /// <summary>从工具调用累积器构建 ToolCallEntry 列表(纯转换)</summary>
    internal static List<ToolCallEntry> BuildToolCallEntriesFromAccumulator(
        Dictionary<int, (string Id, string Name, StringBuilder Arguments)> accumulator) {
        return accumulator.Values
            .Select(tc => new ToolCallEntry {
                Id = tc.Id,
                Name = tc.Name,
                Arguments = tc.Arguments.ToString()
            })
            .ToList();
    }

    /// <summary>构建 MessageDelta 事件的 metadata(FinishReason + Usage + AllToolCalls)</summary>
    internal static Dictionary<string, JsonElement> BuildMessageDeltaMetadata(
        MessageId messageId, string modelName,
        AnthropicStreamingDelta? delta, AnthropicUsage? usage,
        Dictionary<int, (string Id, string Name, StringBuilder Arguments)> toolCallAccumulator) {
        var metadata = new Dictionary<string, JsonElement> {
            ["Id"] = JsonElementHelper.FromString(messageId.Value),
            ["Model"] = JsonElementHelper.FromString(modelName),
            ["FinishReason"] = JsonElementHelper.FromString(delta?.StopReason?.ToValue())
        };

        if (usage != null) {
            var tokenUsage = BuildTokenUsage(usage);
            metadata["Usage"] = JsonElementHelper.FromObject(tokenUsage, NativeJsonContext.Default.TokenUsage);
        }

        if (delta?.StopReason == AnthropicStopReason.ToolUse && toolCallAccumulator.Count > 0) {
            var entries = BuildToolCallEntriesFromAccumulator(toolCallAccumulator);
            metadata["AllToolCalls"] = ToolCallEntry.ToToolCallsJson(entries);
        }

        return metadata;
    }

    /// <summary>检测累积文本是否为完整的 tool_description_request JSON</summary>
    internal static bool IsToolDescriptionRequestComplete(string accumulated) {
        return accumulated.Contains("tool_description_request") && accumulated.TrimEnd().EndsWith('}');
    }

    #endregion

    /// <summary>处理非流式 WebSearchToolResult 块: 提取搜索链接/错误信息写入 textParts,原始 JSON 写入 webSearchResults</summary>
    internal static void ProcessWebSearchToolResult(AnthropicResponseContentBlock block, StringBuilder textParts, List<string> webSearchResults) {
        if (block.Content is not JsonElement contentEl) return;
        if (contentEl.ValueKind != JsonValueKind.Array) {
            var error = contentEl.Deserialize(NativeJsonContext.Default.AnthropicWebSearchErrorDto);
            textParts.Append($"Web search error: {error?.ErrorCode ?? "unknown"}\n");
            return;
        }
        var linkDtos = contentEl.Deserialize(NativeJsonContext.Default.ListAnthropicWebSearchLinkDto);
        if (linkDtos is not null) {
            foreach (var link in linkDtos) {
                if (!string.IsNullOrEmpty(link.Title) && !string.IsNullOrEmpty(link.Url)) {
                    textParts.Append($"[{link.Title}]({link.Url})\n");
                }
            }
        }
        webSearchResults.Add(contentEl.GetRawText());
    }

    /// <summary>构建流式 WebSearchToolResult 的 metadata: 包含搜索链接或错误信息</summary>
    internal static Dictionary<string, JsonElement> BuildWebSearchResultMetadata(
        AnthropicResponseContentBlock contentBlock, MessageId messageId, string modelName) {
        var searchMetadata = new Dictionary<string, JsonElement> {
            ["Id"] = JsonElementHelper.FromString(messageId.Value),
            ["Model"] = JsonElementHelper.FromString(modelName),
            ["web_search_result"] = JsonElementHelper.FromBoolean(true),
            ["tool_use_id"] = JsonElementHelper.FromString(contentBlock.Id ?? "")
        };

        if (contentBlock.Content is not JsonElement contentEl) return searchMetadata;
        if (contentEl.ValueKind == JsonValueKind.Object) {
            var error = contentEl.Deserialize(NativeJsonContext.Default.AnthropicWebSearchErrorDto);
            searchMetadata["search_error"] = JsonElementHelper.FromString(error?.ErrorCode ?? "unknown");
            return searchMetadata;
        }
        if (contentEl.ValueKind != JsonValueKind.Array) return searchMetadata;
        var linkDtos = contentEl.Deserialize(NativeJsonContext.Default.ListAnthropicWebSearchLinkDto);
        if (linkDtos is null) return searchMetadata;
        var links = new StringBuilder();
        foreach (var link in linkDtos) {
            if (!string.IsNullOrEmpty(link.Title) && !string.IsNullOrEmpty(link.Url)) {
                links.Append($"[{link.Title}]({link.Url})\n");
            }
        }
        if (links.Length > 0) {
            searchMetadata["search_links"] = JsonElementHelper.FromString(links.ToString());
        }
        return searchMetadata;
    }

    /// <summary>
    /// 从 partial JSON 中提取 query 字段值并还原转义 — 纯函数,供确定性测试
    /// 正则匹配 "query":"..." 捕获组,再执行 3 次 Replace 还原 \" \\ \n 转义
    /// </summary>
    internal static string? ExtractQueryFromPartialJson(string partialJson) {
        var queryMatch = System.Text.RegularExpressions.Regex.Match(
            partialJson, @"""query""\s*:\s*""((?:[^""\\]|\\.)*)""");
        if (!queryMatch.Success)
            return null;

        var extractedQuery = queryMatch.Groups[1].Value;
        return extractedQuery.Replace("\\\"", "\"")
            .Replace("\\\\", "\\")
            .Replace("\\n", "\n");
    }

    /// <summary>处理流式 InputJsonDelta: 累积 partial json,当检测到 query 更新时返回 StreamEvent(否则 null)</summary>
    internal static StreamEvent? TryBuildQueryUpdateStreamEvent(
        int idx,
        AnthropicStreamingDelta delta,
        Dictionary<int, (string Id, string Name, StringBuilder Arguments)> toolCallAccumulator,
        Dictionary<int, (ToolUseId ToolUseId, string? LastQuery, StringBuilder JsonBuilder, int LastExtractionLength)> serverToolUseTracker,
        MessageId messageId,
        string modelName) {
        if (toolCallAccumulator.TryGetValue(idx, out var existing)) {
            existing.Arguments.Append(delta.PartialJson);
        }

        if (!serverToolUseTracker.TryGetValue(idx, out var tracker))
            return null;

        tracker.JsonBuilder.Append(delta.PartialJson);

        if (tracker.JsonBuilder.Length - tracker.LastExtractionLength < 50)
            return null;

        var partialJson = tracker.JsonBuilder.ToString();
        var extractedQuery = ExtractQueryFromPartialJson(partialJson);
        if (extractedQuery is null)
            return null;

        if (extractedQuery == tracker.LastQuery)
            return null;

        serverToolUseTracker[idx] = (tracker.ToolUseId, extractedQuery, tracker.JsonBuilder, tracker.JsonBuilder.Length);
        var queryUpdateMetadata = new Dictionary<string, JsonElement> {
            ["Id"] = JsonElementHelper.FromString(messageId.Value),
            ["Model"] = JsonElementHelper.FromString(modelName),
            ["server_tool_use"] = JsonElementHelper.FromBoolean(true),
            ["tool_use_id"] = JsonElementHelper.FromString(tracker.ToolUseId.Value),
            ["tool_name"] = JsonElementHelper.FromString("web_search"),
            ["query_update"] = JsonElementHelper.FromString(extractedQuery)
        };
        return new StreamEvent(MessageRole.Assistant, string.Empty, modelName, queryUpdateMetadata);
    }

    private static TokenUsage BuildTokenUsage(AnthropicUsage usage) {
        return CacheProtocol.MapUsage(usage);
    }
}
