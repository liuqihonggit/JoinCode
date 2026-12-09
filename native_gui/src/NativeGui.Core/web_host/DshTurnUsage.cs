namespace JoinCode.Gui.WebHost;

/// <summary>本轮用量 — 前端 TurnUsagePanel 四桶（totalTokens = 四桶之和，对齐前端 tokenTotal 语义）</summary>
internal sealed class DshTurnUsage {
    /// <summary>未缓存输入 token（prompt − cacheRead）</summary>
    public int UncachedInputTokens { get; set; }
    /// <summary>输出 token</summary>
    public int OutputTokens { get; set; }
    /// <summary>缓存读取 token</summary>
    public int CacheReadTokens { get; set; }
    /// <summary>缓存写入 token</summary>
    public int CacheWriteTokens { get; set; }
    /// <summary>总 token（四桶之和）</summary>
    public int TotalTokens { get; set; }
    /// <summary>推理 token（可选，未报告时整键省略）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReasoningTokens { get; set; }
}
