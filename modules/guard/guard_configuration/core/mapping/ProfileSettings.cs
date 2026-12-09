namespace Core.Configuration;

/// <summary>
/// 供应商预设 — vendor 字典的值，命名的供应商/模型/端点组合
/// </summary>
public sealed class ProfileSettings {
    /// <summary>供应商名称（如 test-provider）</summary>
    [JsonPropertyName("provider")]
    public string? Provider { get; init; }

    /// <summary>协议类型（openai-compatible / anthropic / azure）— 决定 API 格式和认证方式</summary>
    [JsonPropertyName("protocol")]
    public string? Protocol { get; init; }

    /// <summary>首选模型 ID — 该供应商的默认模型。</summary>
    [JsonPropertyName("model")]
    public string? Model { get; init; }

    /// <summary>API 端点（如 https://api.example.com/v1）</summary>
    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; init; }

    /// <summary>API Key 环境变量名（如 PROVIDER_API_KEY）</summary>
    [JsonPropertyName("apiKeyEnvVar")]
    public string? ApiKeyEnvVar { get; init; }

    /// <summary>该供应商可用的模型列表 — 配置大于内置，GUI 下拉由此驱动</summary>
    [JsonPropertyName("models")]
    public List<ModelItemConfig> Models { get; init; } = [];

    /// <summary>模型列表拉取端点相对路径（如 "models"、"v1/models"）— 拼接 endpoint 得到完整 URL。null 表示不拉取。</summary>
    [JsonPropertyName("modelsEndpoint")]
    public string? ModelsEndpoint { get; init; }
}
