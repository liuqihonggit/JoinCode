namespace Core.Bridge;

/// <summary>
/// 工作轮询项 — 对齐 TS 端 GET .../work/poll 响应
/// </summary>
public sealed partial class BridgeWorkItem {
    /// <summary>工作 ID</summary>
    [JsonPropertyName("work_id")]
    public required WorkId WorkId { get; init; }

    /// <summary>会话 ID</summary>
    [JsonPropertyName("session_id")]
    public required SessionId SessionId { get; init; }

    /// <summary>SDK URL</summary>
    [JsonPropertyName("sdk_url")]
    public string? SdkUrl { get; init; }

    /// <summary>会话入口令牌</summary>
    [JsonPropertyName("session_ingress_token")]
    public string? SessionIngressToken { get; init; }

    /// <summary>API 基础 URL</summary>
    [JsonPropertyName("api_base_url")]
    public string? ApiBaseUrl { get; init; }

    /// <summary>工作标题</summary>
    [JsonPropertyName("title")]
    public string? Title { get; init; }

    /// <summary>工作类型</summary>
    [JsonPropertyName("work_type")]
    public string? WorkType { get; init; }

    /// <summary>
    /// base64url 编码的工作密钥 — 对齐 TS 端 WorkResponse.secret
    /// 解码后包含 session_ingress_token、api_base_url、use_code_sessions 等
    /// </summary>
    [JsonPropertyName("secret")]
    public string? Secret { get; init; }
}
