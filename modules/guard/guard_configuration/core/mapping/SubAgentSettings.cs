namespace Core.Configuration;

/// <summary>
/// settings.json 的 <c>current.subAgent</c> 节点 — L0-L3 子代理输出防护。
/// <para>每个字段都可空：JSON 只写一部分时，映射层逐字段回落到 <see cref="SubAgentConfig"/> 默认值。</para>
/// </summary>
public sealed class SubAgentSettings {
    /// <summary>L2 自摘要</summary>
    [JsonPropertyName("summary")]
    public SubAgentSummarySettings? Summary { get; init; }

    /// <summary>L3 落盘归档</summary>
    [JsonPropertyName("archive")]
    public SubAgentArchiveSettings? Archive { get; init; }

    /// <summary>算剩余预算 R 时的 reserve token</summary>
    [JsonPropertyName("reserveTokens")]
    public int? ReserveTokens { get; init; }

    /// <summary>固定输出 token 预算（上下文管理器不可用时的回退值）</summary>
    [JsonPropertyName("fallbackOutputTokenBudget")]
    public int? FallbackOutputTokenBudget { get; init; }
}
