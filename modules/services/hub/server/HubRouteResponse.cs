namespace Core.Hub.Server;

/// <summary>按能力路由消息响应 DTO。</summary>
public sealed class HubRouteResponse {
    /// <summary>操作状态（"delivered" 或 "no_agent"）。</summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    /// <summary>被选中的目标 Agent 标识符（成功时）。</summary>
    [JsonPropertyName("agent_id")]
    public AgentId? AgentId { get; init; }
}
