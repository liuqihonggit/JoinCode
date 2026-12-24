namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 代理消息信息
/// </summary>
public sealed record AgentMessageInfo {
    /// <summary>获取来源代理标识。</summary>
    public required AgentId FromAgentId { get; init; }
    /// <summary>获取消息类型。</summary>
    public required string MessageType { get; init; }
    /// <summary>获取消息内容。</summary>
    public required string Content { get; init; }
    /// <summary>获取时间戳。</summary>
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
}
