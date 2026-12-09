namespace Core.Configuration;

/// <summary>
/// 供应商配置文件 — providers_llm/{name}/config.yml 的 DTO（TASK054 P8 物理拆分；ADR 0176 用户格式 YAML）。
/// <para>不含 models 字段 — 模型列表拆到 providers_llm/{name}/models.yml（VendorModelsFile）。</para>
/// </summary>
public sealed class VendorConfigFile {
    /// <summary>供应商名称（如 test-provider）</summary>
    [JsonPropertyName("provider")]
    public string? Provider { get; init; }

    /// <summary>协议类型（openai-compatible / anthropic / azure）</summary>
    [JsonPropertyName("protocol")]
    public string? Protocol { get; init; }

    /// <summary>首选模型 ID</summary>
    [JsonPropertyName("model")]
    public string? Model { get; init; }

    /// <summary>API 端点</summary>
    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; init; }

    /// <summary>API Key 环境变量名</summary>
    [JsonPropertyName("apiKeyEnvVar")]
    public string? ApiKeyEnvVar { get; init; }

    /// <summary>模型列表拉取端点相对路径</summary>
    [JsonPropertyName("modelsEndpoint")]
    public string? ModelsEndpoint { get; init; }
}
