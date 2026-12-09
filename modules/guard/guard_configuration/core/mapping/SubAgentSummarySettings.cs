namespace Core.Configuration;

/// <summary>settings.json 的 <c>current.subAgent.summary</c> 节点</summary>
public sealed class SubAgentSummarySettings {
    /// <summary>是否启用 L2 自摘要（默认 true；关掉则中等超限直接落盘）</summary>
    [JsonPropertyName("auto")]
    public bool? Auto { get; init; }

    /// <summary>LLM 调用失败重试次数</summary>
    [JsonPropertyName("maxRetries")]
    public int? MaxRetries { get; init; }
}
