namespace Core.Bridge;

/// <summary>Bridge 消息 UUID 提取 DTO — 用于 GetUuid</summary>
public sealed class BridgeMessageUuidDto {
    /// <summary>消息 UUID</summary>
    [JsonPropertyName("uuid")]
    public string? Uuid { get; init; }
}
