namespace Core.Bridge;

/// <summary>Bridge 消息内容包装 DTO — message.content(string 或 array)</summary>
public sealed class BridgeMessageContentWrapperDto {
    /// <summary>消息内容(string 或 block 数组)</summary>
    [JsonPropertyName("content")]
    public JsonElement? Content { get; init; }
}
