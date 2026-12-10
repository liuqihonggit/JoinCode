namespace Core.Bridge;

/// <summary>Bridge 消息来源 DTO — origin.kind 判断 human</summary>
public sealed class BridgeOriginDto {
    /// <summary>来源类型(human/api 等)</summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; init; }
}
