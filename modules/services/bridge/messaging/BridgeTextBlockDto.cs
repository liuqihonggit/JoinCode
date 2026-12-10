namespace Core.Bridge;

/// <summary>Bridge 文本块 DTO — content 数组中的 block(type 判断 + text 提取)</summary>
public sealed class BridgeTextBlockDto {
    /// <summary>块类型(text/image 等, discriminated union)</summary>
    [JsonPropertyName("type")]
    public string? Type { get; init; }
    /// <summary>文本内容(type=text 时有效)</summary>
    [JsonPropertyName("text")]
    public string? Text { get; init; }
}
