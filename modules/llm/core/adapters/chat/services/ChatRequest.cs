namespace Api.Chat;

/// <summary>OpenAI 兼容的 chat completion 请求体 — Hub 与 Pipe 查询服务共用。</summary>
internal sealed class ChatRequest {
    /// <summary>模型名称。</summary>
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    /// <summary>消息列表。</summary>
    [JsonPropertyName("messages")]
    public List<OpenAIApiMessage> Messages { get; set; } = new();

    /// <summary>是否启用流式响应。</summary>
    [JsonPropertyName("stream")]
    public bool Stream { get; set; }

    /// <summary>采样温度。</summary>
    [JsonPropertyName("temperature")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? Temperature { get; set; }

    /// <summary>最大生成 token 数。</summary>
    [JsonPropertyName("max_tokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxTokens { get; set; }
}
