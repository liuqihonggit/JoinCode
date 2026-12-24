namespace Core.Bridge;

/// <summary>
/// 会话重连请求 — 对齐 TS 端 POST .../bridge/reconnect
/// </summary>
public sealed partial class BridgeReconnectRequest {
    /// <summary>环境 ID</summary>
    [JsonPropertyName("environment_id")]
    public required EnvironmentId EnvironmentId { get; init; }

    /// <summary>会话 ID</summary>
    [JsonPropertyName("session_id")]
    public required SessionId SessionId { get; init; }
}
