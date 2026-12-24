namespace Core.Hub.Server;

/// <summary>按能力路由消息请求 DTO。</summary>
public sealed class AgentRouteRequest {
    /// <summary>目标能力标签。</summary>
    [JsonPropertyName("capability")]
    public string Capability { get; init; } = string.Empty;

    /// <summary>发送方 Agent 标识符。</summary>
    [JsonPropertyName("from_agent_id")]
    public AgentId FromAgentId { get; init; } = AgentId.Empty;

    /// <summary>消息类型（如 "text"）。</summary>
    [JsonPropertyName("message_type")]
    public string MessageType { get; init; } = "text";

    /// <summary>消息内容。</summary>
    [JsonPropertyName("content")]
    public string? Content { get; init; }
}
