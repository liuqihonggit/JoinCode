namespace Core.Hub.Server;

/// <summary>供应商配置条目 — /config/default 端点返回的供应商信息。</summary>
public sealed class VendorConfigEntry {
    /// <summary>供应商名称。</summary>
    [JsonPropertyName("provider")]
    public string Provider { get; init; } = string.Empty;

    /// <summary>协议类型。</summary>
    [JsonPropertyName("protocol")]
    public string Protocol { get; init; } = string.Empty;

    /// <summary>API 端点。</summary>
    [JsonPropertyName("endpoint")]
    public string Endpoint { get; init; } = string.Empty;

    /// <summary>API Key 环境变量名。</summary>
    [JsonPropertyName("apiKeyEnvVar")]
    public string ApiKeyEnvVar { get; init; } = string.Empty;

    /// <summary>当前模型 ID。</summary>
    [JsonPropertyName("model")]
    public string Model { get; init; } = string.Empty;

    /// <summary>模型列表。</summary>
    [JsonPropertyName("models")]
    public List<VendorModelEntry> Models { get; init; } = [];
}
