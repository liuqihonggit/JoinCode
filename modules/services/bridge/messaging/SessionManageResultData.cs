namespace Core.Bridge;

/// <summary>会话管理结果数据</summary>
public sealed class SessionManageResultData {
    /// <summary>会话 ID</summary>
    [JsonPropertyName("sessionId")]
    public required SessionId SessionId { get; init; }

    /// <summary>会话状态</summary>
    [JsonPropertyName("status")]
    public required string Status { get; init; }
}
