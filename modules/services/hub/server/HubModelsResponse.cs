namespace Core.Hub.Server;

/// <summary>模型列表响应 DTO（兼容 OpenAI /v1/models 格式）。</summary>
public sealed class HubModelsResponse {
    /// <summary>模型列表。</summary>
    [JsonPropertyName("data")]
    public List<HubModelInfo> Data { get; init; } = [];
}
