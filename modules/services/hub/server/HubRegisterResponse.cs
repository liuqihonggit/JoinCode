namespace Core.Hub.Server;

/// <summary>Agent 注册响应 DTO。</summary>
public sealed class HubRegisterResponse {
    /// <summary>操作状态（"ok"）。</summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    /// <summary>Agent 标识符。</summary>
    [JsonPropertyName("agent_id")]
    public AgentId AgentId { get; init; } = AgentId.Empty;
}
