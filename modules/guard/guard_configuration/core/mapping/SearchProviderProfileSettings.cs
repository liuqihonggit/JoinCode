namespace Core.Configuration;

/// <summary>
/// 搜索供应商预设 — searchProviders 字典的值，配置 API KEY 环境变量名 + 优先级 + 启用状态（TASK054）。
/// <para>与 LLM vendor 的 ProfileSettings 分离 — search ≠ LLM，语义独立。</para>
/// <para>apiKeyEnvVar 模式：存环境变量名不存明文 key（安全，复用 vendor 模式）。</para>
/// </summary>
public sealed class SearchProviderProfileSettings {
    /// <summary>API Key 环境变量名（如 TAVILY_API_KEY、SERPER_API_KEY）— 不存明文 key</summary>
    [JsonPropertyName("apiKeyEnvVar")]
    public string? ApiKeyEnvVar { get; init; }

    /// <summary>端点环境变量名（SearXNG 用，如 SEARXNG_URL）— 其他供应商通常不需要</summary>
    [JsonPropertyName("endpointEnvVar")]
    public string? EndpointEnvVar { get; init; }

    /// <summary>优先级（数字越小越优先，如 DeepSeek=90、Tavily=100、Serper=200、Brave=300、SearXNG=400、Anthropic=500、SubAgent=999）</summary>
    [JsonPropertyName("priority")]
    public int Priority { get; init; }

    /// <summary>是否启用 — false 时跳过该供应商，默认 true</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;
}
