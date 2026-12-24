namespace Core.Bridge;

/// <summary>Bridge 请求 ID 提取 DTO — 用于 GetRequestId(PropertyNameCaseInsensitive 自动兼容 camelCase)</summary>
public sealed class BridgeRequestIdDto {
    /// <summary>请求 ID</summary>
    [JsonPropertyName("request_id")]
    public RequestId? RequestId { get; init; }
}
