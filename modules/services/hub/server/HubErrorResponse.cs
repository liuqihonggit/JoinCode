namespace Core.Hub.Server;

/// <summary>错误响应 DTO。</summary>
public sealed class HubErrorResponse {
    /// <summary>错误描述。</summary>
    [JsonPropertyName("error")]
    public string Error { get; init; } = string.Empty;
}
