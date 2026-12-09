namespace Core.Hub.Server;

/// <summary>状态响应 DTO。</summary>
public sealed class HubStatusResponse {
    /// <summary>操作状态（如 "ok"、"delivered"、"broadcast"）。</summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;
}
