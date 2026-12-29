namespace Core.Context.Compact;

/// <summary>
/// MapReduce 上下文折叠配置值 — 构造期从参数目录快照（DSG084）。
/// </summary>
public sealed record ContextMapFoldOptions {
    /// <summary>单块 map 的 token 预算。</summary>
    public int ChunkTokenBudget { get; init; }
    /// <summary>单块 map 输出 token 上限。</summary>
    public int MapSummaryMaxTokens { get; init; }
    /// <summary>顶层交接文档/根 map token 上限。</summary>
    public int ReduceMaxTokens { get; init; }
    /// <summary>生成/存档/切换硬超时（毫秒）。</summary>
    public int WriteTimeoutMs { get; init; }
    /// <summary>单次 recall_map 返回内容 token 上限。</summary>
    public int RetrievalMaxTokens { get; init; }

    /// <summary>从参数目录读取当前值；消费方在构造期调用以形成快照。</summary>
    /// <returns>配置快照。</returns>
    public static ContextMapFoldOptions FromCatalog() => new() {
        ChunkTokenBudget = FeatureFlagCatalog.GetInt("ContextMapFold.ChunkTokenBudget"),
        MapSummaryMaxTokens = FeatureFlagCatalog.GetInt("ContextMapFold.MapSummaryMaxTokens"),
        ReduceMaxTokens = FeatureFlagCatalog.GetInt("ContextMapFold.ReduceMaxTokens"),
        WriteTimeoutMs = FeatureFlagCatalog.GetInt("ContextMapFold.WriteTimeoutMs"),
        RetrievalMaxTokens = FeatureFlagCatalog.GetInt("ContextMapRetrieval.MaxTokens"),
    };
}
