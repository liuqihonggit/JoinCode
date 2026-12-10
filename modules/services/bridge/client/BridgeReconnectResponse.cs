namespace Core.Bridge;

/// <summary>
/// 会话重连响应 — 对齐 TS 端 POST .../bridge/reconnect 响应
/// </summary>
public sealed partial class BridgeReconnectResponse {
    /// <summary>SDK URL</summary>
    [JsonPropertyName("sdk_url")]
    public string? SdkUrl { get; init; }

    /// <summary>会话入口令牌</summary>
    [JsonPropertyName("session_ingress_token")]
    public string? SessionIngressToken { get; init; }

    /// <summary>API 基础 URL</summary>
    [JsonPropertyName("api_base_url")]
    public string? ApiBaseUrl { get; init; }
}
