namespace Core.Bridge;

/// <summary>Bridge 入站消息字段提取 DTO — 用于 ExtractInboundMessageFields</summary>
public sealed class BridgeInboundMessageFieldsDto {
    /// <summary>消息内容(string 或 block 数组)</summary>
    [JsonPropertyName("content")]
    public JsonElement? Content { get; init; }
    /// <summary>消息 UUID</summary>
    [JsonPropertyName("uuid")]
    public string? Uuid { get; init; }
}
