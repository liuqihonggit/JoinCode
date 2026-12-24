namespace Core.Hub.Server;

/// <summary>
/// Hub Anthropic 协议翻译层 — 客户端只说 OpenAI Chat Completions，上游只说 Anthropic Messages。
/// <para>请求：OpenAI JSON → <c>/v1/messages</c> 请求体；响应：Anthropic JSON → OpenAI <c>chat.completion</c>。
/// 用 JsonDocument 读 + Utf8JsonWriter 写（AOT 安全、无字符串拼接），不反向依赖 LLM 模块。</para>
/// <para>映射口径对齐 <c>AnthropicQueryService</c> 直连路径：max_tokens 缺省 4096、tool_calls ⇄ tool_use、
/// tool 消息 ⇄ tool_result、stop_reason ⇄ finish_reason、thinking 预算来自 reasoning_effort。</para>
/// </summary>
internal static class AnthropicProtocolTranslator {
    internal const int DefaultMaxTokens = 4096;

    private const string RoleUser = "user";
    private const string RoleAssistant = "assistant";
    private const string RoleTool = "tool";
    private const string RoleSystem = "system";

    internal static bool IsStream(JsonElement root)
        => root.TryGetProperty("stream", out var value) && value.ValueKind == JsonValueKind.True;

    #region 请求翻译

    internal static string TranslateRequest(string openAiJson) {
        using var doc = JsonDocument.Parse(openAiJson);
        return TranslateRequest(doc.RootElement);
    }

    internal static string TranslateRequest(JsonElement root) {
        var thinkingBudget = ResolveThinkingBudget(root);
        var maxTokens = ReadInt(root, "max_tokens") ?? DefaultMaxTokens;
        // Anthropic 要求 budget_tokens < max_tokens — effort 高于默认上限时抬 max_tokens 避免 400
        if (thinkingBudget is { } budget && maxTokens <= budget)
            maxTokens = budget + 1024;

        var toolChoiceNone = string.Equals(ReadString(root, "tool_choice"), "none", StringComparison.Ordinal);
        var tools = toolChoiceNone ? [] : CollectTools(root);

        var messages = CollectMessageElements(root);
        var systemText = BuildSystemText(messages);
        var outMessages = BuildOutMessages(messages);

        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            writer.WriteString("model", ReadString(root, "model") ?? string.Empty);
            writer.WriteNumber("max_tokens", maxTokens);
            writer.WriteBoolean("stream", IsStream(root));

            if (ReadDouble(root, "temperature") is { } temperature)
                writer.WriteNumber("temperature", Math.Clamp(temperature, 0d, 1d));
            if (ReadDouble(root, "top_p") is { } topP)
                writer.WriteNumber("top_p", topP);

            if (!string.IsNullOrEmpty(systemText))
                writer.WriteString("system", systemText);

            WriteMessages(writer, outMessages);

            if (tools.Count > 0) {
                WriteTools(writer, tools);
                WriteToolChoice(writer, root);
            }

            if (thinkingBudget is { } budgetTokens) {
                writer.WritePropertyName("thinking");
                writer.WriteStartObject();
                writer.WriteString("type", "enabled");
                writer.WriteNumber("budget_tokens", budgetTokens);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static int? ResolveThinkingBudget(JsonElement root) {
        var byEffort = ReadString(root, "reasoning_effort") switch {
            "low" => 4000,
            "medium" => 10000,
            "high" => 32000,
            _ => (int?)null
        };
        if (byEffort is not null) return byEffort;

        if (root.TryGetProperty("thinking", out var thinking) &&
            string.Equals(ReadString(thinking, "type"), "enabled", StringComparison.Ordinal))
            return 10000;
        return null;
    }

    private static List<JsonElement> CollectMessageElements(JsonElement root) {
        if (!root.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array)
            return [];
        return [.. messages.EnumerateArray()];
    }

    private static string BuildSystemText(List<JsonElement> messages) {
        var parts = new List<string>();
        foreach (var message in messages) {
            if (!string.Equals(ReadString(message, "role"), RoleSystem, StringComparison.Ordinal)) continue;
            var text = ReadContentText(message);
            if (!string.IsNullOrEmpty(text)) parts.Add(text);
        }
        return string.Join("\n\n", parts);
    }

    private static List<AnthropicOutMessage> BuildOutMessages(List<JsonElement> messages) {
        var result = new List<AnthropicOutMessage>();
        var pendingToolResults = new List<AnthropicOutBlock>();

        foreach (var message in messages) {
            var role = ReadString(message, "role") ?? string.Empty;
            if (string.Equals(role, RoleSystem, StringComparison.Ordinal)) continue;

            if (string.Equals(role, RoleTool, StringComparison.Ordinal)) {
                pendingToolResults.Add(BuildToolResultBlock(message));
                continue;
            }

            FlushToolResults(result, pendingToolResults);

            if (string.Equals(role, RoleUser, StringComparison.Ordinal)) {
                AddOrMergeMessage(result, RoleUser, BuildContentBlocks(message));
            } else if (string.Equals(role, RoleAssistant, StringComparison.Ordinal)) {
                var blocks = BuildAssistantBlocks(message);
                if (blocks.Count > 0) AddOrMergeMessage(result, RoleAssistant, blocks);
            }
        }

        FlushToolResults(result, pendingToolResults);
        return result;
    }

    private static void FlushToolResults(List<AnthropicOutMessage> result, List<AnthropicOutBlock> pending) {
        if (pending.Count == 0) return;
        result.Add(new AnthropicOutMessage(RoleUser, [.. pending]));
        pending.Clear();
    }

    private static void AddOrMergeMessage(List<AnthropicOutMessage> result, string role, List<AnthropicOutBlock> blocks) {
        if (blocks.Count == 0) return;
        if (result.Count > 0 && string.Equals(result[^1].Role, role, StringComparison.Ordinal)) {
            result[^1].Blocks.AddRange(blocks);
            return;
        }
        result.Add(new AnthropicOutMessage(role, blocks));
    }

    private static List<AnthropicOutBlock> BuildContentBlocks(JsonElement message) {
        var blocks = new List<AnthropicOutBlock>();
        if (!message.TryGetProperty("content", out var content)) return blocks;

        if (content.ValueKind == JsonValueKind.String) {
            var text = content.GetString();
            if (!string.IsNullOrEmpty(text)) blocks.Add(new AnthropicTextOutBlock(text));
        } else if (content.ValueKind == JsonValueKind.Array) {
            foreach (var part in content.EnumerateArray()) AppendContentPart(blocks, part);
        }
        return blocks;
    }

    private static List<AnthropicOutBlock> BuildAssistantBlocks(JsonElement message) {
        var blocks = BuildContentBlocks(message);

        if (message.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array) {
            foreach (var toolCall in toolCalls.EnumerateArray()) {
                if (!toolCall.TryGetProperty("function", out var function)) continue;
                var name = ReadString(function, "name");
                if (string.IsNullOrEmpty(name)) continue;
                blocks.Add(new AnthropicToolUseOutBlock(
                    ReadString(toolCall, "id") ?? string.Empty,
                    name,
                    NormalizeArguments(ReadString(function, "arguments"))));
            }
        }
        return blocks;
    }

    private static void AppendContentPart(List<AnthropicOutBlock> blocks, JsonElement part) {
        switch (ReadString(part, "type")) {
            case "text":
            var text = ReadString(part, "text");
            if (!string.IsNullOrEmpty(text)) blocks.Add(new AnthropicTextOutBlock(text));
            break;

            case "image_url":
            if (!part.TryGetProperty("image_url", out var imageUrl)) break;
            var url = ReadString(imageUrl, "url");
            if (!string.IsNullOrEmpty(url)) blocks.Add(ParseImageUrl(url));
            break;
        }
    }

    private static AnthropicImageOutBlock ParseImageUrl(string url) {
        const string dataPrefix = "data:";
        if (url.StartsWith(dataPrefix, StringComparison.Ordinal)) {
            var semicolon = url.IndexOf(';');
            var comma = semicolon < 0 ? -1 : url.IndexOf(',', semicolon);
            if (semicolon > dataPrefix.Length && comma > semicolon) {
                var mediaType = url[dataPrefix.Length..semicolon];
                var data = url[(comma + 1)..];
                return new AnthropicImageOutBlock(mediaType, data, null);
            }
        }
        // 非 data URI 视为可访问外链 — Anthropic 支持 source.type=url
        return new AnthropicImageOutBlock(null, null, url);
    }

    private static AnthropicToolResultOutBlock BuildToolResultBlock(JsonElement message) {
        var content = new List<AnthropicOutBlock>();
        if (message.TryGetProperty("content", out var body)) {
            if (body.ValueKind == JsonValueKind.String) {
                content.Add(new AnthropicTextOutBlock(body.GetString() ?? string.Empty));
            } else if (body.ValueKind == JsonValueKind.Array) {
                foreach (var part in body.EnumerateArray()) AppendContentPart(content, part);
            }
        }
        return new AnthropicToolResultOutBlock(ToolUseId.From(ReadString(message, "tool_call_id")), content);
    }

    /// <summary>Anthropic 的 tool_use.input 必须是对象 — 非法 JSON 参数包一层 _raw 保留原文。</summary>
    private static string NormalizeArguments(string? arguments) {
        if (string.IsNullOrWhiteSpace(arguments)) return "{}";
        try {
            using var doc = JsonDocument.Parse(arguments);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                return doc.RootElement.GetRawText();
        } catch (JsonException ex) {
            Console.WriteLine($"[AnthropicProtocolTranslator] tool_calls.arguments 不是合法 JSON，按 _raw 透传: {ex.Message}");
        }

        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            writer.WriteString("_raw", arguments);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static List<(string Name, string? Description, string ParametersJson)> CollectTools(JsonElement root) {
        var ordered = new List<(string Name, string? Description, string ParametersJson)>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        AppendTools(root, "tools", ordered, index);
        // 两阶段工具加载：tool_descriptions 是发现后的完整定义，覆盖同名基础定义并追加新工具
        AppendTools(root, "tool_descriptions", ordered, index);
        return ordered;
    }

    private static void AppendTools(
        JsonElement root,
        string propertyName,
        List<(string Name, string? Description, string ParametersJson)> ordered,
        Dictionary<string, int> index) {
        if (!root.TryGetProperty(propertyName, out var tools) || tools.ValueKind != JsonValueKind.Array) return;

        foreach (var tool in tools.EnumerateArray()) {
            if (!tool.TryGetProperty("function", out var function)) continue;
            var name = ReadString(function, "name");
            if (string.IsNullOrEmpty(name)) continue;

            var description = ReadString(function, "description");
            var parameters = function.TryGetProperty("parameters", out var p) && p.ValueKind == JsonValueKind.Object
                ? p.GetRawText()
                : """{"type":"object"}""";

            if (index.TryGetValue(name, out var existing)) {
                ordered[existing] = (name, description, parameters);
            } else {
                index[name] = ordered.Count;
                ordered.Add((name, description, parameters));
            }
        }
    }

    private static void WriteMessages(Utf8JsonWriter writer, List<AnthropicOutMessage> messages) {
        writer.WritePropertyName("messages");
        writer.WriteStartArray();
        foreach (var message in messages) {
            writer.WriteStartObject();
            writer.WriteString("role", message.Role);
            writer.WritePropertyName("content");
            writer.WriteStartArray();
            foreach (var block in message.Blocks) WriteBlock(writer, block);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteBlock(Utf8JsonWriter writer, AnthropicOutBlock block) {
        var pending = new Stack<(AnthropicOutBlock? Block, bool Closing)>();
        pending.Push((block, false));
        while (pending.Count > 0) {
            var (current, closing) = pending.Pop();
            if (closing) {
                writer.WriteEndArray();
                writer.WriteEndObject();
                continue;
            }
            if (current is null) continue;
            switch (current) {
                case AnthropicTextOutBlock text:
                writer.WriteStartObject();
                writer.WriteString("type", "text");
                writer.WriteString("text", text.Text);
                writer.WriteEndObject();
                break;

                case AnthropicImageOutBlock image:
                writer.WriteStartObject();
                writer.WriteString("type", "image");
                writer.WritePropertyName("source");
                writer.WriteStartObject();
                if (image.Url is not null) {
                    writer.WriteString("type", "url");
                    writer.WriteString("url", image.Url);
                } else {
                    writer.WriteString("type", "base64");
                    writer.WriteString("media_type", image.MediaType);
                    writer.WriteString("data", image.Base64Data);
                }
                writer.WriteEndObject();
                writer.WriteEndObject();
                break;

                case AnthropicToolUseOutBlock toolUse:
                writer.WriteStartObject();
                writer.WriteString("type", "tool_use");
                writer.WriteString("id", toolUse.Id);
                writer.WriteString("name", toolUse.Name);
                writer.WritePropertyName("input");
                writer.WriteRawValue(toolUse.InputJson, skipInputValidation: true);
                writer.WriteEndObject();
                break;

                case AnthropicToolResultOutBlock toolResult:
                if (WriteToolResultBlock(writer, toolResult, pending)) continue;
                break;
            }
        }
    }

    private static bool WriteToolResultBlock(Utf8JsonWriter writer, AnthropicToolResultOutBlock toolResult, Stack<(AnthropicOutBlock? Block, bool Closing)> pending) {
        writer.WriteStartObject();
        writer.WriteString("type", "tool_result");
        writer.WriteString("tool_use_id", toolResult.ToolUseId.Value);
        writer.WritePropertyName("content");
        if (toolResult.Content.Count == 0) {
            writer.WriteStringValue(string.Empty);
        } else if (toolResult.Content is [AnthropicTextOutBlock single]) {
            writer.WriteStringValue(single.Text);
        } else {
            writer.WriteStartArray();
            pending.Push((null, true));
            for (var i = toolResult.Content.Count - 1; i >= 0; i--) {
                pending.Push((toolResult.Content[i], false));
            }
            return true;
        }
        writer.WriteEndObject();
        return false;
    }

    private static void WriteTools(Utf8JsonWriter writer, List<(string Name, string? Description, string ParametersJson)> tools) {
        writer.WritePropertyName("tools");
        writer.WriteStartArray();
        foreach (var (name, description, parameters) in tools) {
            writer.WriteStartObject();
            writer.WriteString("name", name);
            if (!string.IsNullOrEmpty(description))
                writer.WriteString("description", description);
            writer.WritePropertyName("input_schema");
            writer.WriteRawValue(parameters, skipInputValidation: true);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteToolChoice(Utf8JsonWriter writer, JsonElement root) {
        if (!root.TryGetProperty("tool_choice", out var choice)) return;

        if (choice.ValueKind == JsonValueKind.String) {
            var value = choice.GetString();
            writer.WritePropertyName("tool_choice");
            writer.WriteStartObject();
            writer.WriteString("type", value is "required" or "any" ? "any" : "auto");
            writer.WriteEndObject();
        } else if (choice.ValueKind == JsonValueKind.Object &&
                   choice.TryGetProperty("function", out var function) &&
                   ReadString(function, "name") is { Length: > 0 } name) {
            writer.WritePropertyName("tool_choice");
            writer.WriteStartObject();
            writer.WriteString("type", "tool");
            writer.WriteString("name", name);
            writer.WriteEndObject();
        }
    }

    #endregion

    #region 响应翻译

    internal static string TranslateResponse(string anthropicJson) {
        using var doc = JsonDocument.Parse(anthropicJson);
        var root = doc.RootElement;

        var (text, thinking, toolCalls) = ExtractContentBlocks(root);

        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            writer.WriteString("id", ReadString(root, "id") ?? string.Empty);
            writer.WriteString("object", "chat.completion");
            writer.WriteNumber("created", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            writer.WriteString("model", ReadString(root, "model") ?? string.Empty);

            writer.WritePropertyName("choices");
            writer.WriteStartArray();
            writer.WriteStartObject();
            writer.WriteNumber("index", 0);
            writer.WritePropertyName("message");
            writer.WriteStartObject();
            writer.WriteString("role", RoleAssistant);
            if (text.Length > 0)
                writer.WriteString("content", text.ToString());
            else
                writer.WriteNull("content");
            if (thinking.Length > 0)
                writer.WriteString("reasoning_content", thinking.ToString());
            if (toolCalls.Count > 0)
                WriteToolCalls(writer, toolCalls);
            writer.WriteEndObject();
            writer.WriteString("finish_reason", MapStopReason(ReadString(root, "stop_reason"), toolCalls.Count > 0));
            writer.WriteEndObject();
            writer.WriteEndArray();

            WriteUsage(writer, root);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static (StringBuilder Text, StringBuilder Thinking, List<(string Id, string Name, string InputJson)> ToolCalls)
        ExtractContentBlocks(JsonElement root) {
        var text = new StringBuilder();
        var thinking = new StringBuilder();
        var toolCalls = new List<(string Id, string Name, string InputJson)>();

        if (!root.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            return (text, thinking, toolCalls);

        foreach (var block in content.EnumerateArray()) {
            switch (ReadString(block, "type")) {
                case "text":
                    text.Append(ReadString(block, "text"));
                    break;
                case "thinking":
                    thinking.Append(ReadString(block, "thinking"));
                    break;
                case "tool_use":
                    toolCalls.Add((
                        ReadString(block, "id") ?? string.Empty,
                        ReadString(block, "name") ?? string.Empty,
                        block.TryGetProperty("input", out var input) ? input.GetRawText() : "{}"));
                    break;
            }
        }
        return (text, thinking, toolCalls);
    }

    private static void WriteToolCalls(Utf8JsonWriter writer, List<(string Id, string Name, string InputJson)> toolCalls) {
        writer.WritePropertyName("tool_calls");
        writer.WriteStartArray();
        for (var i = 0; i < toolCalls.Count; i++) {
            var toolCall = toolCalls[i];
            writer.WriteStartObject();
            writer.WriteNumber("index", i);
            writer.WriteString("id", toolCall.Id);
            writer.WriteString("type", "function");
            writer.WritePropertyName("function");
            writer.WriteStartObject();
            writer.WriteString("name", toolCall.Name);
            writer.WriteString("arguments", toolCall.InputJson);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    internal static string MapStopReason(string? stopReason, bool hasToolCalls) => stopReason switch {
        "tool_use" => "tool_calls",
        "max_tokens" => "length",
        "refusal" => "content_filter",
        "end_turn" or "stop_sequence" or "pause_turn" or null => hasToolCalls ? "tool_calls" : "stop",
        _ => "stop"
    };

    private static void WriteUsage(Utf8JsonWriter writer, JsonElement root) {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) return;
        var (promptTokens, completionTokens, cacheReadTokens) = ReadUsageFields(usage);

        writer.WritePropertyName("usage");
        writer.WriteStartObject();
        writer.WriteNumber("prompt_tokens", promptTokens);
        writer.WriteNumber("completion_tokens", completionTokens);
        writer.WriteNumber("total_tokens", promptTokens + completionTokens);
        if (cacheReadTokens > 0) {
            writer.WritePropertyName("prompt_tokens_details");
            writer.WriteStartObject();
            writer.WriteNumber("cached_tokens", cacheReadTokens);
            writer.WriteEndObject();
            writer.WriteNumber("prompt_cache_hit_tokens", cacheReadTokens);
            writer.WriteNumber("prompt_cache_miss_tokens", promptTokens - cacheReadTokens);
        }
        writer.WriteEndObject();
    }

    /// <summary>Anthropic 的 input_tokens 不含缓存部分 — OpenAI 的 prompt_tokens 是总输入。</summary>
    private static (int PromptTokens, int CompletionTokens, int CacheReadTokens) ReadUsageFields(JsonElement usage) {
        var input = ReadInt(usage, "input_tokens") ?? 0;
        var cacheRead = ReadInt(usage, "cache_read_input_tokens") ?? 0;
        var cacheCreation = ReadInt(usage, "cache_creation_input_tokens") ?? 0;
        var output = ReadInt(usage, "output_tokens") ?? 0;
        return (input + cacheRead + cacheCreation, output, cacheRead);
    }

    internal static string TranslateError(string body) {
        string? message = null;
        string? type = null;
        try {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object) {
                message = ReadString(error, "message");
                type = ReadString(error, "type");
            }
        } catch (JsonException ex) {
            Console.WriteLine($"[AnthropicProtocolTranslator] 上游错误体不是合法 JSON，按原文截断透传: {ex.Message}");
        }

        message ??= body.Length > 500 ? body[..500] : body;

        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            writer.WritePropertyName("error");
            writer.WriteStartObject();
            writer.WriteString("message", message);
            writer.WriteString("type", type ?? "upstream_error");
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    #endregion

    #region JSON 读取辅助

    internal static string? ReadString(JsonElement element, string propertyName)
        => element.ValueKind == JsonValueKind.Object &&
           element.TryGetProperty(propertyName, out var value) &&
           value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    internal static int? ReadInt(JsonElement element, string propertyName)
        => element.ValueKind == JsonValueKind.Object &&
           element.TryGetProperty(propertyName, out var value) &&
           value.ValueKind == JsonValueKind.Number &&
           value.TryGetInt32(out var number)
            ? number
            : null;

    private static double? ReadDouble(JsonElement element, string propertyName)
        => element.ValueKind == JsonValueKind.Object &&
           element.TryGetProperty(propertyName, out var value) &&
           value.ValueKind == JsonValueKind.Number &&
           value.TryGetDouble(out var number)
            ? number
            : null;

    private static string ReadContentText(JsonElement message) {
        if (!message.TryGetProperty("content", out var content)) return string.Empty;
        if (content.ValueKind == JsonValueKind.String) return content.GetString() ?? string.Empty;
        if (content.ValueKind != JsonValueKind.Array) return string.Empty;

        var text = new StringBuilder();
        foreach (var part in content.EnumerateArray()) {
            if (string.Equals(ReadString(part, "type"), "text", StringComparison.Ordinal))
                text.Append(ReadString(part, "text"));
        }
        return text.ToString();
    }

    #endregion

    #region 中间模型

    /// <summary>翻译中间态消息 — role + 协议无关内容块列表，写出时才落成 Anthropic JSON。</summary>
    private sealed class AnthropicOutMessage(string role, List<AnthropicOutBlock> blocks) {
        /// <summary>Anthropic 消息角色（user / assistant）。</summary>
        public string Role { get; } = role;
        /// <summary>消息内容块（text / image / tool_use / tool_result）。</summary>
        public List<AnthropicOutBlock> Blocks { get; } = blocks;
    }

    private abstract record AnthropicOutBlock;

    private sealed record AnthropicTextOutBlock(string Text) : AnthropicOutBlock;

    private sealed record AnthropicImageOutBlock(string? MediaType, string? Base64Data, string? Url) : AnthropicOutBlock;

    private sealed record AnthropicToolUseOutBlock(string Id, string Name, string InputJson) : AnthropicOutBlock;

    private sealed record AnthropicToolResultOutBlock(ToolUseId ToolUseId, List<AnthropicOutBlock> Content) : AnthropicOutBlock;

    #endregion
}
