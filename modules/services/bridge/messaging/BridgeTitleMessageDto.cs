namespace Core.Bridge;

/// <summary>Bridge 标题文本提取 DTO — 用于 ExtractTitleText 的固定字段提取</summary>
public sealed class BridgeTitleMessageDto {
    /// <summary>是否为元消息</summary>
    [JsonPropertyName("isMeta")]
    public bool? IsMeta { get; init; }
    /// <summary>工具使用结果(存在即跳过标题提取)</summary>
    [JsonPropertyName("toolUseResult")]
    public JsonElement? ToolUseResult { get; init; }
    /// <summary>是否为压缩摘要</summary>
    [JsonPropertyName("isCompactSummary")]
    public bool? IsCompactSummary { get; init; }
    /// <summary>消息来源</summary>
    [JsonPropertyName("origin")]
    public BridgeOriginDto? Origin { get; init; }
    /// <summary>消息体(content 包装层)</summary>
    [JsonPropertyName("message")]
    public BridgeMessageContentWrapperDto? Message { get; init; }
}
