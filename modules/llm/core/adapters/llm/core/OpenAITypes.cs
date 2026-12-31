
namespace Api.LLM;

internal sealed class OpenAIChatRequest {
    /// <summary>获取或设置模型名称。</summary>
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    /// <summary>获取或设置消息列表。</summary>
    [JsonPropertyName("messages")]
    public List<OpenAIApiMessage> Messages { get; set; } = new();

    /// <summary>获取或设置是否启用流式响应。</summary>
    [JsonPropertyName("stream")]
    public bool Stream { get; set; }

    /// <summary>
    /// 流式响应选项 — stream=true 时设置 include_usage=true,
    /// 使 OpenAI API 在最后一个 chunk 返回 usage 字段(含 cached_tokens)。
    /// </summary>
    [JsonPropertyName("stream_options")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OpenAIStreamOptions? StreamOptions { get; set; }

    /// <summary>获取或设置采样温度。</summary>
    [JsonPropertyName("temperature")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? Temperature { get; set; }

    /// <summary>获取或设置最大生成 token 数。</summary>
    [JsonPropertyName("max_tokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxTokens { get; set; }

    /// <summary>获取或设置核采样概率。</summary>
    [JsonPropertyName("top_p")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? TopP { get; set; }

    /// <summary>获取或设置频率惩罚。</summary>
    [JsonPropertyName("frequency_penalty")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? FrequencyPenalty { get; set; }

    /// <summary>获取或设置存在惩罚。</summary>
    [JsonPropertyName("presence_penalty")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? PresencePenalty { get; set; }

    /// <summary>获取或设置工具列表。</summary>
    [JsonPropertyName("tools")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public List<OpenAITool> Tools { get; set; } = [];

    /// <summary>获取或设置工具选择策略。</summary>
    [JsonPropertyName("tool_choice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolChoice { get; set; }

    /// <summary>
    /// 两阶段工具加载 — MCP 工具分组（只有组名+工具名，不含完整 schema）
    /// LLM 通过 ToolSearch 按需加载完整描述。null 时不序列化，真实 LLM API 忽略此字段。
    /// </summary>
    [JsonPropertyName("tool_groups")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public List<OpenAIToolGroup> ToolGroups { get; set; } = [];

    /// <summary>
    /// 两阶段工具加载 — 工具完整描述（第二次请求发送，响应 tool_description_request 后）
    /// </summary>
    [JsonPropertyName("tool_descriptions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public List<OpenAITool> ToolDescriptions { get; set; } = [];

    /// <summary>获取或设置推理努力级别。</summary>
    [JsonPropertyName("reasoning_effort")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasoningEffort { get; set; }

    /// <summary>获取或设置回复详略程度（low/medium/high）— gpt-5 系列 Chat Completions 参数。</summary>
    [JsonPropertyName("verbosity")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Verbosity { get; set; }

    /// <summary>
    /// 思考模式开关 — DeepSeek V4 扩展字段,thinking:{"type":"enabled"} 开启思考模式
    /// </summary>
    [JsonPropertyName("thinking")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OpenAIThinkingOptions? Thinking { get; set; }

    /// <summary>
    /// 提示词缓存键 — DeepSeek/sensenova 等供应商通过此字段启用 prompt caching,
    /// 同一缓存键的请求前缀可命中缓存,大幅减少 TPM 消耗。
    /// 使用会话 ID 作为缓存键,确保同一会话内的请求共享缓存。
    /// </summary>
    [JsonPropertyName("prompt_cache_key")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PromptCacheKey { get; set; }
}

/// <summary>
/// OpenAI 流式响应选项 — 控制 stream 模式下的额外数据返回。
/// 真实 API: stream_options.include_usage=true 时, 最后一个 chunk 包含 usage 字段。
/// </summary>
internal sealed record OpenAIStreamOptions {
    /// <summary>获取或设置是否在最后一个 chunk 包含 usage 字段。</summary>
    [JsonPropertyName("include_usage")]
    public bool IncludeUsage { get; init; }
}

/// <summary>
/// OpenAI 消息内容 — 支持 string 或 List&lt;OpenAIContentPart&gt; 两种形态
/// 对齐 AnthropicMessageContent — 纯文本时序列化为 string，多模态时序列化为 content part 数组
/// 使用 JsonConverter 实现 AOT 兼容的多态序列化（DeepSeek vision / OpenAI vision 等多模态模型）
/// </summary>
[JsonConverter(typeof(OpenAIMessageContentConverter))]
internal sealed class OpenAIMessageContent {
    /// <summary>获取文本内容。</summary>
    public string? Text { get; init; }
    /// <summary>获取多模态内容块列表。</summary>
    public List<OpenAIContentPart> Parts { get; init; } = [];

    public static implicit operator OpenAIMessageContent?(string? text) =>
        text is null ? null : new() { Text = text };

    public static implicit operator OpenAIMessageContent?(List<OpenAIContentPart> parts) =>
        new() { Parts = parts };
}

/// <summary>
/// OpenAI content part — 多模态内容块，type=text 时填 Text，type=image_url 时填 ImageUrl
/// 对齐 OpenAI Chat Completions content block 格式（DeepSeek vision 兼容）
/// </summary>
internal sealed class OpenAIContentPart {
    /// <summary>获取或设置内容块类型。</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = AnthropicContentBlockType.Text.ToValue();

    /// <summary>获取或设置文本内容。</summary>
    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }

    /// <summary>获取或设置图片 URL。</summary>
    [JsonPropertyName("image_url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OpenAIImageUrl? ImageUrl { get; set; }
}

/// <summary>
/// OpenAI image_url — url 为 data:image/xxx;base64,... 内联格式或 http(s) 外链
/// </summary>
internal sealed class OpenAIImageUrl {
    /// <summary>获取或设置图片 URL。</summary>
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    /// <summary>detail 级别 — low/high/original/auto，DeepSeek vision 支持</summary>
    [JsonPropertyName("detail")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Detail { get; set; }
}

internal sealed class OpenAIApiMessage {
    /// <summary>获取或设置消息角色。</summary>
    [JsonPropertyName("role")]
    public string Role { get; set; } = string.Empty;

    /// <summary>获取或设置消息内容。</summary>
    [JsonPropertyName("content")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OpenAIMessageContent? Content { get; set; }

    /// <summary>获取或设置推理内容。</summary>
    [JsonPropertyName("reasoning_content")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasoningContent { get; set; }

    /// <summary>获取或设置工具调用列表。</summary>
    [JsonPropertyName("tool_calls")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public List<OpenAIToolCall> ToolCalls { get; set; } = [];

    /// <summary>获取或设置工具调用 ID。</summary>
    [JsonPropertyName("tool_call_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ToolCallId? ToolCallId { get; set; }

    /// <summary>获取或设置名称。</summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
}

internal sealed class OpenAIChatResponse {
    /// <summary>获取或设置响应 ID。</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>获取或设置对象类型。</summary>
    [JsonPropertyName("object")]
    public string Object { get; set; } = string.Empty;

    /// <summary>获取或设置创建时间戳。</summary>
    [JsonPropertyName("created")]
    public long Created { get; set; }

    /// <summary>获取或设置模型名称。</summary>
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    /// <summary>获取或设置选项列表。</summary>
    [JsonPropertyName("choices")]
    public List<OpenAIChoice> Choices { get; set; } = new();

    /// <summary>获取或设置 token 用量。</summary>
    [JsonPropertyName("usage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OpenAIUsage? Usage { get; set; }
}

/// <summary>
/// OpenAI API Usage 响应模型 — 映射到 <see cref="JoinCode.Abstractions.LLM.Chat.TokenUsage"/> 时：
/// PromptTokens → PromptTokens, CompletionTokens → CompletionTokens,
/// PromptCacheHitTokens + PromptCacheMissTokens → CacheCreationInputTokens/CacheReadInputTokens
/// </summary>
internal sealed class OpenAIUsage {
    /// <summary>获取或设置提示 token 数。</summary>
    [JsonPropertyName("prompt_tokens")]
    public int PromptTokens { get; set; }

    /// <summary>获取或设置完成 token 数。</summary>
    [JsonPropertyName("completion_tokens")]
    public int CompletionTokens { get; set; }

    /// <summary>获取或设置总 token 数。</summary>
    [JsonPropertyName("total_tokens")]
    public int TotalTokens { get; set; }

    /// <summary>获取或设置提示 token 详情。</summary>
    [JsonPropertyName("prompt_tokens_details")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OpenAIPromptTokensDetails? PromptTokensDetails { get; set; }

    /// <summary>获取或设置提示缓存命中 token 数。</summary>
    [JsonPropertyName("prompt_cache_hit_tokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PromptCacheHitTokens { get; set; }

    /// <summary>获取或设置提示缓存未命中 token 数。</summary>
    [JsonPropertyName("prompt_cache_miss_tokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PromptCacheMissTokens { get; set; }
}

internal sealed class OpenAIPromptTokensDetails {
    /// <summary>获取或设置缓存 token 数。</summary>
    [JsonPropertyName("cached_tokens")]
    public int CachedTokens { get; set; }
}

internal sealed class OpenAIChoice {
    /// <summary>获取或设置选项索引。</summary>
    [JsonPropertyName("index")]
    public int Index { get; set; }

    /// <summary>获取或设置消息。</summary>
    [JsonPropertyName("message")]
    public OpenAIApiMessage Message { get; set; } = new();

    /// <summary>获取或设置增量消息。</summary>
    [JsonPropertyName("delta")]
    public OpenAIApiMessage? Delta { get; set; }

    /// <summary>获取或设置结束原因。</summary>
    [JsonPropertyName("finish_reason")]
    public string? FinishReason { get; set; }
}

internal sealed class OpenAIChatChunk {
    /// <summary>获取或设置 chunk ID。</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>获取或设置对象类型。</summary>
    [JsonPropertyName("object")]
    public string Object { get; set; } = string.Empty;

    /// <summary>获取或设置创建时间戳。</summary>
    [JsonPropertyName("created")]
    public long Created { get; set; }

    /// <summary>获取或设置模型名称。</summary>
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    /// <summary>获取或设置选项列表。</summary>
    [JsonPropertyName("choices")]
    public List<OpenAIChoice> Choices { get; set; } = new();

    /// <summary>
    /// 流式最终 chunk 的 usage 字段。
    /// 真实 OpenAI API: stream_options.include_usage=true 时,
    /// 最后一个 chunk (choices 为空) 包含 usage 字段(含 prompt_tokens_details.cached_tokens)。
    /// 中间 chunk 的 usage 为 null。
    /// </summary>
    [JsonPropertyName("usage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OpenAIUsage? Usage { get; set; }

    /// <summary>原始 SSE JSON（由 SendStreamingRequestAsync 注入，不参与序列化）。</summary>
    [JsonIgnore]
    public string? RawJson { get; set; }
}

internal sealed class OpenAITool {
    /// <summary>获取或设置工具类型。</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = "function";

    /// <summary>获取或设置函数定义。</summary>
    [JsonPropertyName("function")]
    public OpenAIFunctionDefinition Function { get; set; } = new();
}

internal sealed class OpenAIFunctionDefinition {
    /// <summary>获取或设置函数名称。</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>获取或设置函数描述。</summary>
    [JsonPropertyName("description")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }

    /// <summary>获取或设置函数参数。</summary>
    [JsonPropertyName("parameters")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OpenAIFunctionParameters? Parameters { get; set; }
}

internal sealed class OpenAIFunctionParameters : InputSchemaBase {
    /// <summary>获取或设置参数属性字典。</summary>
    [JsonPropertyName("properties")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Dictionary<string, OpenAIParameterProperty> Properties { get; set; } = [];
}

internal sealed class OpenAIParameterProperty : SchemaProperty {
    /// <summary>获取或设置枚举值列表。</summary>
    [JsonPropertyName("enum")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public List<string> Enum { get; set; } = [];
}

internal sealed class OpenAIToolCall {
    /// <summary>获取或设置工具调用索引。</summary>
    [JsonPropertyName("index")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Index { get; set; }

    /// <summary>获取或设置工具调用 ID。</summary>
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    /// <summary>获取或设置工具调用类型。</summary>
    [JsonPropertyName("type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; set; }

    /// <summary>获取或设置工具调用函数。</summary>
    [JsonPropertyName("function")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OpenAIToolCallFunction? Function { get; set; }
}

internal sealed class OpenAIToolCallFunction {
    /// <summary>获取或设置函数名称。</summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    /// <summary>获取或设置函数参数 JSON 字符串。</summary>
    [JsonPropertyName("arguments")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Arguments { get; set; }
}

/// <summary>
/// DeepSeek V4 思考模式选项 — thinking:{"type":"enabled"} 开启思考模式
/// </summary>
internal sealed record OpenAIThinkingOptions {
    /// <summary>获取或设置思考类型。</summary>
    [JsonPropertyName("type")]
    public string Type { get; init; } = string.Empty;
}

/// <summary>
/// 两阶段工具加载 — MCP 工具分组（只有组名+工具名，不含完整 schema）
/// </summary>
public sealed class OpenAIToolGroup {
    /// <summary>获取或设置分组名称。</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>获取或设置工具名称列表。</summary>
    [JsonPropertyName("tools")]
    public List<string> Tools { get; set; } = new();
}

/// <summary>
/// OpenAIMessageContent 的 AOT 兼容序列化转换器
/// 序列化：Text 非空 → 写字符串，Parts 非空 → 写 content part 数组
/// 反序列化：JSON 字符串 → Text，JSON 数组 → Parts
/// 对齐 AnthropicMessageContentConverter — 支持 OpenAI/DeepSeek vision 多模态 content
/// </summary>
internal sealed class OpenAIMessageContentConverter : JsonConverter<OpenAIMessageContent?> {
    public override OpenAIMessageContent? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if (reader.TokenType == JsonTokenType.String)
            return new OpenAIMessageContent { Text = reader.GetString() };

        if (reader.TokenType == JsonTokenType.StartArray) {
            var parts = new List<OpenAIContentPart>();
            using var doc = JsonDocument.ParseValue(ref reader);
            foreach (var element in doc.RootElement.EnumerateArray()) {
                var part = element.Deserialize(NativeJsonContext.Default.OpenAIContentPart);
                if (part is not null)
                    parts.Add(part);
            }
            return new OpenAIMessageContent { Parts = parts };
        }

        return null;
    }

    public override void Write(Utf8JsonWriter writer, OpenAIMessageContent? value, JsonSerializerOptions options) {
        if (value is null) {
            writer.WriteNullValue();
            return;
        }

        if (value.Text is not null) {
            writer.WriteStringValue(value.Text);
            return;
        }

        if (value.Parts.Count > 0) {
            writer.WriteStartArray();
            foreach (var part in value.Parts)
                JsonSerializer.Serialize(writer, part, NativeJsonContext.Default.OpenAIContentPart);
            writer.WriteEndArray();
            return;
        }

        writer.WriteNullValue();
    }
}
