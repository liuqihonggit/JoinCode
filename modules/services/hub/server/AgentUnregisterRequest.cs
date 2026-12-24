namespace Core.Hub.Server;

/// <summary>Agent 注销请求 DTO。</summary>
public sealed class AgentUnregisterRequest {
    /// <summary>Agent 标识符。</summary>
    [JsonPropertyName("agent_id")]
    public AgentId AgentId { get; init; } = AgentId.Empty;
}
