namespace Core.Hub.Server;

/// <summary>Agent 心跳请求 DTO。</summary>
public sealed class AgentHeartbeatRequest {
    /// <summary>Agent 标识符。</summary>
    [JsonPropertyName("agent_id")]
    public string AgentId { get; init; } = string.Empty;
}
