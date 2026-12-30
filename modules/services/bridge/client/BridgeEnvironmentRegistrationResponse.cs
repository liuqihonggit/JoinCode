namespace Core.Bridge;

/// <summary>
/// Bridge 环境注册响应 — 对齐 TS 端 POST /v1/environments/bridge 响应
/// </summary>
public sealed partial class BridgeEnvironmentRegistrationResponse {
    /// <summary>环境 ID</summary>
    [JsonPropertyName("environment_id")]
    public required EnvironmentId EnvironmentId { get; init; }

    /// <summary>Bridge ID</summary>
    [JsonPropertyName("bridge_id")]
    public required BridgeId BridgeId { get; init; }

    /// <summary>会话入口 URL</summary>
    [JsonPropertyName("session_ingress_url")]
    public string? SessionIngressUrl { get; init; }
}
