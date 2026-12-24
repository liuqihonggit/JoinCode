namespace Core.Hub.Server;

/// <summary>Agent 注册请求 DTO。</summary>
public sealed class AgentRegisterRequest {
    /// <summary>Agent 标识符。</summary>
    [JsonPropertyName("agent_id")]
    public AgentId AgentId { get; init; } = AgentId.Empty;

    /// <summary>会话标识符（可选）。</summary>
    [JsonPropertyName("session_id")]
    public SessionId? SessionId { get; init; }

    /// <summary>能力标签列表（可选，用于按能力路由）。</summary>
    [JsonPropertyName("capabilities")]
    public List<string> Capabilities { get; init; } = [];
}
