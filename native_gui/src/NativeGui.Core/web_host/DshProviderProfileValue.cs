namespace JoinCode.Gui.WebHost;

/// <summary>单个供应商的连接配置（字段名对齐前端 llm-deepseek 布局）</summary>
internal sealed class DshProviderProfileValue {
    /// <summary>API 端点（映射引擎 endpoint）</summary>
    [JsonPropertyName("baseURL")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BaseUrl { get; set; }
    /// <summary>凭据引用名（映射引擎 apiKeyEnvVar）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ApiKeyEnv { get; set; }
    /// <summary>默认模型 ID</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Model { get; set; }
    /// <summary>模型清单（前端模型编辑器逐行读写）</summary>
    public List<DshProviderModelValue> Models { get; set; } = [];
}
