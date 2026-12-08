namespace Core.Hub.Server;

/// <summary>
/// Anthropic SSE 事件流 → OpenAI <c>chat.completion.chunk</c> 翻译器（有状态，每个上游流建一个实例）。
/// <para>事件映射：message_start → role 首块；text_delta → delta.content；thinking_delta → delta.reasoning_content；
/// content_block_start(tool_use)/input_json_delta → delta.tool_calls 分片；message_delta → finish_reason + usage；
/// message_stop → 由调用方补 <c>[DONE]</c>。</para>
/// </summary>
internal sealed class AnthropicStreamEventTranslator {
    private string _messageId = string.Empty;
    private string _model = string.Empty;
    private long _created;
    private int _inputTokens;
    private int _cacheReadTokens;
    private int _cacheCreationTokens;
    private int _outputTokens;
    private string? _stopReason;

    /// <summary>是否已收到 message_stop — 调用方据此结束读循环并补发 [DONE]。</summary>
    internal bool IsCompleted { get; private set; }

    /// <summary>翻译单个 Anthropic SSE data 负载；返回 null 表示该事件无需下发给客户端。</summary>
    internal string? Translate(string data) {
        JsonDocument doc;
        try {
            doc = JsonDocument.Parse(data);
        } catch (JsonException) {
            return null;
        }

        using (doc) {
            var root = doc.RootElement;
            switch (AnthropicProtocolTranslator.ReadString(root, "type")) {
                case "message_start":
                return HandleMessageStart(root);

                case "content_block_start":
                return HandleContentBlockStart(root);

                case "content_block_delta":
                return HandleContentBlockDelta(root);

                case "message_delta":
                return HandleMessageDelta(root);

                case "message_stop":
                IsCompleted = true;
                return null;

                case "error":
                return BuildErrorChunk(root);

                default:
                // ping 等心跳事件不映射
                return null;
            }
        }
    }

    private string HandleMessageStart(JsonElement root) {
        if (root.TryGetProperty("message", out var message)) {
            _messageId = AnthropicProtocolTranslator.ReadString(message, "id") ?? string.Empty;
            _model = AnthropicProtocolTranslator.ReadString(message, "model") ?? string.Empty;
            if (message.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object) {
                _inputTokens = AnthropicProtocolTranslator.ReadInt(usage, "input_tokens") ?? 0;
                _cacheReadTokens = AnthropicProtocolTranslator.ReadInt(usage, "cache_read_input_tokens") ?? 0;
                _cacheCreationTokens = AnthropicProtocolTranslator.ReadInt(usage, "cache_creation_input_tokens") ?? 0;
                _outputTokens = AnthropicProtocolTranslator.ReadInt(usage, "output_tokens") ?? 0;
            }
        }

        _created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return SerializeChunk(writer => {
            writer.WriteString("role", "assistant");
            writer.WriteString("content", string.Empty);
        }, finishReason: null, includeUsage: false);
    }

    private string? HandleContentBlockStart(JsonElement root) {
        if (!root.TryGetProperty("content_block", out var block) ||
            !string.Equals(AnthropicProtocolTranslator.ReadString(block, "type"), "tool_use", StringComparison.Ordinal))
            return null;

        var index = AnthropicProtocolTranslator.ReadInt(root, "index") ?? 0;
        var id = AnthropicProtocolTranslator.ReadString(block, "id") ?? string.Empty;
        var name = AnthropicProtocolTranslator.ReadString(block, "name") ?? string.Empty;

        return SerializeChunk(writer => {
            writer.WritePropertyName("tool_calls");
            writer.WriteStartArray();
            writer.WriteStartObject();
            writer.WriteNumber("index", index);
            writer.WriteString("id", id);
            writer.WriteString("type", "function");
            writer.WritePropertyName("function");
            writer.WriteStartObject();
            writer.WriteString("name", name);
            writer.WriteString("arguments", string.Empty);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndArray();
        }, finishReason: null, includeUsage: false);
    }

    private string? HandleContentBlockDelta(JsonElement root) {
        if (!root.TryGetProperty("delta", out var delta)) return null;
        var deltaType = AnthropicProtocolTranslator.ReadString(delta, "type");

        if (string.Equals(deltaType, "text_delta", StringComparison.Ordinal)) {
            var text = AnthropicProtocolTranslator.ReadString(delta, "text");
            if (text is null) return null;
            return SerializeChunk(writer => writer.WriteString("content", text), finishReason: null, includeUsage: false);
        }

        if (string.Equals(deltaType, "thinking_delta", StringComparison.Ordinal)) {
            var thinking = AnthropicProtocolTranslator.ReadString(delta, "thinking");
            if (thinking is null) return null;
            return SerializeChunk(writer => writer.WriteString("reasoning_content", thinking), finishReason: null, includeUsage: false);
        }

        if (string.Equals(deltaType, "input_json_delta", StringComparison.Ordinal)) {
            var partialJson = AnthropicProtocolTranslator.ReadString(delta, "partial_json");
            if (partialJson is null) return null;
            var index = AnthropicProtocolTranslator.ReadInt(root, "index") ?? 0;
            return SerializeChunk(writer => {
                writer.WritePropertyName("tool_calls");
                writer.WriteStartArray();
                writer.WriteStartObject();
                writer.WriteNumber("index", index);
                writer.WritePropertyName("function");
                writer.WriteStartObject();
                writer.WriteString("arguments", partialJson);
                writer.WriteEndObject();
                writer.WriteEndObject();
                writer.WriteEndArray();
            }, finishReason: null, includeUsage: false);
        }

        return null;
    }

    private string HandleMessageDelta(JsonElement root) {
        if (root.TryGetProperty("delta", out var delta))
            _stopReason = AnthropicProtocolTranslator.ReadString(delta, "stop_reason") ?? _stopReason;
        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            _outputTokens = AnthropicProtocolTranslator.ReadInt(usage, "output_tokens") ?? _outputTokens;

        var finishReason = AnthropicProtocolTranslator.MapStopReason(
            _stopReason, hasToolCalls: string.Equals(_stopReason, "tool_use", StringComparison.Ordinal));
        return SerializeChunk(_ => { }, finishReason, includeUsage: true);
    }

    private string BuildErrorChunk(JsonElement root) {
        string? message = null;
        string? type = null;
        if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object) {
            message = AnthropicProtocolTranslator.ReadString(error, "message");
            type = AnthropicProtocolTranslator.ReadString(error, "type");
        }

        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            writer.WritePropertyName("error");
            writer.WriteStartObject();
            writer.WriteString("message", message ?? "upstream stream error");
            writer.WriteString("type", type ?? "upstream_error");
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private string SerializeChunk(Action<Utf8JsonWriter> writeDelta, string? finishReason, bool includeUsage) {
        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            writer.WriteString("id", _messageId);
            writer.WriteString("object", "chat.completion.chunk");
            writer.WriteNumber("created", _created);
            writer.WriteString("model", _model);
            writer.WritePropertyName("choices");
            writer.WriteStartArray();
            writer.WriteStartObject();
            writer.WriteNumber("index", 0);
            writer.WritePropertyName("delta");
            writer.WriteStartObject();
            writeDelta(writer);
            writer.WriteEndObject();
            if (finishReason is null)
                writer.WriteNull("finish_reason");
            else
                writer.WriteString("finish_reason", finishReason);
            writer.WriteEndObject();
            writer.WriteEndArray();

            if (includeUsage) {
                var promptTokens = _inputTokens + _cacheReadTokens + _cacheCreationTokens;
                writer.WritePropertyName("usage");
                writer.WriteStartObject();
                writer.WriteNumber("prompt_tokens", promptTokens);
                writer.WriteNumber("completion_tokens", _outputTokens);
                writer.WriteNumber("total_tokens", promptTokens + _outputTokens);
                if (_cacheReadTokens > 0) {
                    writer.WritePropertyName("prompt_tokens_details");
                    writer.WriteStartObject();
                    writer.WriteNumber("cached_tokens", _cacheReadTokens);
                    writer.WriteEndObject();
                    writer.WriteNumber("prompt_cache_hit_tokens", _cacheReadTokens);
                    writer.WriteNumber("prompt_cache_miss_tokens", promptTokens - _cacheReadTokens);
                }
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
