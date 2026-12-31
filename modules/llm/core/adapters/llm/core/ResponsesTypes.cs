
namespace Api.LLM;

/// <summary>
/// Responses API 请求 — OpenAI/DeepSeek Responses API 格式(POST /responses)
/// 用 input + instructions 而非 messages,支持 reasoning effort
/// </summary>
public sealed class ResponsesRequest {
    /// <summary>获取或设置模型标识。</summary>
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    /// <summary>
    /// 输入 — 字符串或输入 item 列表(JsonElement 支持联合类型,AOT 友好)
    /// </summary>
    [JsonPropertyName("input")]
    public JsonElement Input { get; set; }

    /// <summary>获取或设置指令文本。</summary>
    [JsonPropertyName("instructions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Instructions { get; set; }

    /// <summary>获取或设置是否启用流式响应。</summary>
    [JsonPropertyName("stream")]
    public bool Stream { get; set; }

    /// <summary>获取或设置采样温度。</summary>
    [JsonPropertyName("temperature")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? Temperature { get; set; }

    /// <summary>获取或设置核采样概率阈值。</summary>
    [JsonPropertyName("top_p")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? TopP { get; set; }

    /// <summary>获取或设置最大输出 Token 数。</summary>
    [JsonPropertyName("max_output_tokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxOutputTokens { get; set; }

    /// <summary>获取或设置工具列表。</summary>
    [JsonPropertyName("tools")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public List<ResponsesTool> Tools { get; set; } = [];

    /// <summary>获取或设置工具选择策略。</summary>
    [JsonPropertyName("tool_choice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolChoice { get; set; }

    /// <summary>
    /// 两阶段工具加载 — MCP 工具分组（只有组名+工具名，不含完整 schema）
    /// </summary>
    [JsonPropertyName("tool_groups")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public List<OpenAIToolGroup> ToolGroups { get; set; } = [];

    /// <summary>
    /// 两阶段工具加载 — 工具完整描述（第二次请求发送，响应 tool_description_request 后）
    /// </summary>
    [JsonPropertyName("tool_descriptions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public List<ResponsesTool> ToolDescriptions { get; set; } = [];

    /// <summary>获取或设置推理配置。</summary>
    [JsonPropertyName("reasoning")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResponsesReasoning? Reasoning { get; set; }

    /// <summary>获取或设置输出文本配置（text.verbosity）。</summary>
    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResponsesTextOptions? Text { get; set; }
}

public sealed class ResponsesReasoning {
    /// <summary>获取或设置推理强度。</summary>
    [JsonPropertyName("effort")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Effort { get; set; }

    /// <summary>获取或设置推理摘要详略（auto/concise/detailed）。</summary>
    [JsonPropertyName("summary")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Summary { get; set; }
}

/// <summary>Responses API 输出文本配置 — text.verbosity。</summary>
public sealed class ResponsesTextOptions {
    /// <summary>获取或设置回复详略程度（low/medium/high）。</summary>
    [JsonPropertyName("verbosity")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Verbosity { get; set; }
}

public sealed class ResponsesTool {
    /// <summary>获取或设置工具类型。</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = "function";

    /// <summary>获取或设置工具名称。</summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    /// <summary>获取或设置工具描述。</summary>
    [JsonPropertyName("description")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }

    /// <summary>获取或设置工具参数 schema。</summary>
    [JsonPropertyName("parameters")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Parameters { get; set; }
}

/// <summary>
/// Responses API 响应 — output 数组(message/reasoning/function_call items)+ output_text 便捷字段
/// </summary>
public sealed class ResponsesResponse {
    /// <summary>获取或设置响应标识。</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>获取或设置对象类型。</summary>
    [JsonPropertyName("object")]
    public string Object { get; set; } = string.Empty;

    /// <summary>获取或设置模型标识。</summary>
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    /// <summary>获取或设置响应状态。</summary>
    [JsonPropertyName("status")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Status { get; set; }

    /// <summary>获取或设置输出 item 列表。</summary>
    [JsonPropertyName("output")]
    public List<ResponsesOutputItem> Output { get; set; } = new();

    /// <summary>
    /// 输出文本便捷字段 —  assistant 文本内容拼接
    /// </summary>
    [JsonPropertyName("output_text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OutputText { get; set; }

    /// <summary>获取或设置用量统计。</summary>
    [JsonPropertyName("usage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResponsesUsage? Usage { get; set; }
}

/// <summary>
/// Responses API 输出 item — type 为 message/reasoning/function_call
/// </summary>
public sealed class ResponsesOutputItem {
    /// <summary>获取或设置 item 类型。</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    /// <summary>获取或设置角色。</summary>
    [JsonPropertyName("role")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Role { get; set; }

    /// <summary>获取或设置内容列表。</summary>
    [JsonPropertyName("content")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public List<ResponsesContent> Content { get; set; } = [];

    /// <summary>获取或设置工具名称。</summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    /// <summary>获取或设置工具调用参数。</summary>
    [JsonPropertyName("arguments")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Arguments { get; set; }

    /// <summary>获取或设置工具调用标识。</summary>
    [JsonPropertyName("call_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CallId { get; set; }
}

public sealed class ResponsesContent {
    /// <summary>获取或设置内容类型。</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    /// <summary>获取或设置文本内容。</summary>
    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }
}

public sealed class ResponsesUsage {
    /// <summary>获取或设置输入 Token 数。</summary>
    [JsonPropertyName("input_tokens")]
    public int InputTokens { get; set; }

    /// <summary>获取或设置输出 Token 数。</summary>
    [JsonPropertyName("output_tokens")]
    public int OutputTokens { get; set; }

    /// <summary>获取或设置输入 Token 详情。</summary>
    [JsonPropertyName("input_tokens_details")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResponsesTokenDetails? InputTokensDetails { get; set; }

    /// <summary>获取或设置输出 Token 详情。</summary>
    [JsonPropertyName("output_tokens_details")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResponsesTokenDetails? OutputTokensDetails { get; set; }
}

public sealed class ResponsesTokenDetails {
    /// <summary>获取或设置缓存命中 Token 数。</summary>
    [JsonPropertyName("cached_tokens")]
    public int CachedTokens { get; set; }

    /// <summary>获取或设置推理 Token 数。</summary>
    [JsonPropertyName("reasoning_tokens")]
    public int ReasoningTokens { get; set; }
}

// === Responses API input item DTO（替代手写 JSON 拼接） ===

/// <summary>Responses API input item — message/function_call_output/function_call/reasoning 统一 DTO</summary>
public sealed record ResponsesInputItemDto {
    /// <summary>类型(message/function_call_output/function_call/reasoning)</summary>
    [JsonPropertyName("type")]
    public string Type { get; init; } = "";
    /// <summary>角色(message 时用)</summary>
    [JsonPropertyName("role")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Role { get; init; }
    /// <summary>内容数组(message/reasoning 时用)</summary>
    [JsonPropertyName("content")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ResponsesInputContentDto>? Content { get; init; }
    /// <summary>调用 ID(function_call_output/function_call 时用)</summary>
    [JsonPropertyName("call_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CallId { get; init; }
    /// <summary>输出(function_call_output 时用)</summary>
    [JsonPropertyName("output")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Output { get; init; }
    /// <summary>函数名(function_call 时用)</summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }
    /// <summary>参数(function_call 时用)</summary>
    [JsonPropertyName("arguments")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Arguments { get; init; }
}

/// <summary>Responses API input content item</summary>
public sealed class ResponsesInputContentDto {
    /// <summary>类型(input_text/output_text/reasoning_text)</summary>
    [JsonPropertyName("type")]
    public string Type { get; init; } = "";
    /// <summary>文本</summary>
    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; init; }
}

/// <summary>JSON Schema DTO（BuildParameters 用）</summary>
internal sealed record JsonSchemaDto {
    /// <summary>类型(固定 object)</summary>
    [JsonPropertyName("type")]
    public string Type { get; init; } = "object";
    /// <summary>属性字典</summary>
    [JsonPropertyName("properties")]
    public Dictionary<string, JsonSchemaPropertyDto> Properties { get; init; } = new();
    /// <summary>必填字段列表(可选)</summary>
    [JsonPropertyName("required")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Required { get; init; }
}

/// <summary>JSON Schema 属性 DTO</summary>
internal sealed class JsonSchemaPropertyDto {
    /// <summary>类型(string/number/boolean/array/object)</summary>
    [JsonPropertyName("type")]
    public string Type { get; init; } = "";
    /// <summary>描述(可选)</summary>
    [JsonPropertyName("description")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; init; }
}

// === Responses SSE 事件 DTO（替代 TryGetProperty 链式提取） ===

/// <summary>Responses SSE delta 事件 — response.output_text.delta / response.reasoning_text.delta</summary>
public sealed class ResponsesDeltaEvent {
    /// <summary>获取或设置增量文本。</summary>
    [JsonPropertyName("delta")]
    public string? Delta { get; set; }
}

/// <summary>Responses SSE function_call_arguments.delta 事件</summary>
public sealed class ResponsesFunctionCallArgsDeltaEvent {
    /// <summary>获取或设置工具调用 item 标识。</summary>
    [JsonPropertyName("item_id")]
    public string? ItemId { get; set; }

    /// <summary>获取或设置增量参数文本。</summary>
    [JsonPropertyName("delta")]
    public string? Delta { get; set; }
}

/// <summary>Responses function_call item — call_id/name/id 提取</summary>
public sealed class ResponsesFunctionCallItem {
    /// <summary>获取或设置工具调用标识。</summary>
    [JsonPropertyName("call_id")]
    public string? CallId { get; set; }

    /// <summary>获取或设置工具名称。</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>获取或设置 item 标识。</summary>
    [JsonPropertyName("id")]
    public string? Id { get; set; }
}

/// <summary>Responses SSE 事件信封 — response.completed/incomplete/failed 的 response 子对象</summary>
public sealed class ResponsesEventEnvelope {
    /// <summary>获取或设置 response 子对象。</summary>
    [JsonPropertyName("response")]
    public ResponsesEventResponse? Response { get; set; }
}

/// <summary>Responses SSE 事件 response 子对象 — usage + error</summary>
public sealed class ResponsesEventResponse {
    /// <summary>获取或设置用量统计。</summary>
    [JsonPropertyName("usage")]
    public ResponsesUsage? Usage { get; set; }

    /// <summary>获取或设置错误对象(原始 JSON)。</summary>
    [JsonPropertyName("error")]
    public JsonElement Error { get; set; }
}

/// <summary>ToolCalls Metadata 数组元素 DTO — Id/Name/Arguments(PascalCase)</summary>
public sealed class ToolCallMetadataDto {
    /// <summary>获取或设置工具调用标识。</summary>
    [JsonPropertyName("Id")]
    public string? Id { get; set; }

    /// <summary>获取或设置工具名称。</summary>
    [JsonPropertyName("Name")]
    public string? Name { get; set; }

    /// <summary>获取或设置工具调用参数 JSON。</summary>
    [JsonPropertyName("Arguments")]
    public string? Arguments { get; set; }
}