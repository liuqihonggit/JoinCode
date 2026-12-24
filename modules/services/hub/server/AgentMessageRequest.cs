namespace Core.Hub.Server;

/// <summary>Agent 间消息转发请求 DTO。</summary>
public sealed class AgentMessageRequest {
    /// <summary>发送方 Agent 标识符。</summary>
    [JsonPropertyName("from_agent_id")]
    public AgentId FromAgentId { get; init; } = AgentId.Empty;

    /// <summary>接收方 Agent 标识符（null 表示广播）。</summary>
    [JsonPropertyName("to_agent_id")]
    public AgentId? ToAgentId { get; init; }

    /// <summary>消息类型（如 "text"）。</summary>
    [JsonPropertyName("message_type")]
    public string MessageType { get; init; } = "text";

    /// <summary>消息内容。</summary>
    [JsonPropertyName("content")]
    public string? Content { get; init; }

    /// <summary>消息时间戳。</summary>
    [JsonPropertyName("timestamp")]
    public DateTimeOffset Timestamp { get; init; }
}
