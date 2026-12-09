namespace Core.Hub.Server;

/// <summary>健康检查响应 DTO。</summary>
public sealed class HubHealthResponse {
    /// <summary>服务器状态（"ok"）。</summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    /// <summary>已连接 Agent 数量。</summary>
    [JsonPropertyName("agents")]
    public int Agents { get; init; }

    /// <summary>已注册 Provider 数量。</summary>
    [JsonPropertyName("providers")]
    public int Providers { get; init; }
}
