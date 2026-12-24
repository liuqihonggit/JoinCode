namespace JoinCode.Abstractions.LLM.Chat;

/// <summary>
/// 消息修复器 — 修复对话历史中悬空的工具调用与超长工具结果
/// </summary>
public static class MessageHealer {
    private const string SyntheticToolResultPlaceholder = "<tool_use_error>Tool call was interrupted or its result was lost. Please retry if needed.</tool_use_error>";

    /// <summary>
    /// 修复消息列表 — 为悬空的工具调用补充合成结果，截断超长工具结果
    /// </summary>
    /// <param name="messages">原始消息列表</param>
    /// <param name="maxToolResultChars">工具结果最大字符数</param>
    /// <returns>修复后的消息列表</returns>
    public static IReadOnlyList<ApiMessage> Heal(
        IReadOnlyList<ApiMessage> messages,
        int? maxToolResultChars = null) {
        ArgumentNullException.ThrowIfNull(messages);

        if (messages.Count == 0) return [];

        var effectiveMaxToolResultChars = maxToolResultChars ?? FeatureFlagCatalog.GetInt("MessageHealer.DefaultMaxToolResultChars"); // yaml默认 50000

        var result = new List<ApiMessage>(messages.Count);
        var pendingToolCallIds = new HashSet<string>();

        for (var i = 0; i < messages.Count; i++) {
            var msg = messages[i];

            if (msg.Role == MessageRole.Assistant && HasToolCalls(msg)) {
                var toolCallIds = ExtractToolCallIds(msg);
                pendingToolCallIds.UnionWith(toolCallIds);

                var isLast = i == messages.Count - 1;
                var nextIsToolResult = !isLast && messages[i + 1].Role == MessageRole.Tool;

                if (isLast || !nextIsToolResult) {
                    result.Add(new ApiMessage(MessageRole.Assistant, !string.IsNullOrWhiteSpace(msg.Content) ? msg.Content : "[Tool use interrupted]"));

                    foreach (var id in toolCallIds) {
                        pendingToolCallIds.Remove(id);
                        result.Add(CreateSyntheticToolResult(ToolCallId.From(id)));
                    }
                    continue;
                }

                result.Add(msg);
                continue;
            }

            if (msg.Role == MessageRole.Tool) {
                var toolCallId = ExtractToolCallId(msg);
                if (toolCallId == null || !pendingToolCallIds.Contains(toolCallId.Value)) {
                    continue;
                }

                pendingToolCallIds.Remove(toolCallId.Value);

                var content = msg.Content;
                if (content != null && content.Length > effectiveMaxToolResultChars) {
                    content = string.Concat(
                        content.AsSpan(0, effectiveMaxToolResultChars),
                        "\n...[truncated]");
                }

                result.Add(new ApiMessage(MessageRole.Tool, content, msg.Metadata));
                continue;
            }

            result.Add(msg);
        }

        return result;
    }

    private static ApiMessage CreateSyntheticToolResult(ToolCallId toolCallId) {
        return new ApiMessage(
            MessageRole.Tool,
            SyntheticToolResultPlaceholder,
            new Dictionary<string, JsonElement> {
                ["ToolCallId"] = JsonElementHelper.FromString(toolCallId.Value),
                ["IsSynthetic"] = JsonElementHelper.FromBoolean(true)
            });
    }

    private static bool HasToolCalls(ApiMessage msg) {
        return msg.Metadata != null &&
            (msg.Metadata.ContainsKey("AllToolCalls") || msg.Metadata.ContainsKey("ToolCalls"));
    }

    private static List<string> ExtractToolCallIds(ApiMessage msg) {
        var ids = new List<string>();
        var seen = new HashSet<string>();

        if (msg.Metadata != null && msg.Metadata.TryGetValue("AllToolCalls", out var allToolCallsObj) && allToolCallsObj.ValueKind == JsonValueKind.Array) {
            foreach (var item in allToolCallsObj.EnumerateArray()) {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("Id", out var tcIdProp) ||
                    tcIdProp.ValueKind != JsonValueKind.String) {
                    continue;
                }
                var tcIdStr = tcIdProp.GetString();
                if (tcIdStr != null && seen.Add(tcIdStr))
                    ids.Add(tcIdStr);
            }
        }

        if (msg.Metadata != null && msg.Metadata.TryGetValue("ToolCalls", out var toolCallsObj) && toolCallsObj.ValueKind == JsonValueKind.Array) {
            foreach (var item in toolCallsObj.EnumerateArray()) {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("Id", out var tcIdProp) ||
                    tcIdProp.ValueKind != JsonValueKind.String) {
                    continue;
                }
                var tcIdStr = tcIdProp.GetString();
                if (tcIdStr != null && seen.Add(tcIdStr)) {
                    ids.Add(tcIdStr);
                }
            }
        }

        return ids;
    }

    private static ToolCallId? ExtractToolCallId(ApiMessage msg) {
        if (msg.Metadata != null && msg.Metadata.TryGetValue("ToolCallId", out var idObj) && idObj.TryGetString(out var id)) {
            return ToolCallId.From(id);
        }
        return null;
    }
}