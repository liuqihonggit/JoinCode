namespace Core.Hub.Server;

/// <summary>Agent 列表响应 DTO。</summary>
public sealed class HubAgentsResponse {
    /// <summary>已注册的 Agent 列表。</summary>
    [JsonPropertyName("agents")]
    public List<AgentInfo> Agents { get; init; } = [];
}
