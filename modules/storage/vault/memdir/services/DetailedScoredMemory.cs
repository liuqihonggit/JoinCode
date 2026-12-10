namespace Core.Memdir;

/// <summary>
/// 带分数的记忆
/// </summary>
public sealed record DetailedScoredMemory {
    /// <summary>
    /// 记忆条目
    /// </summary>
    public required MemoryEntry Memory { get; init; }

    /// <summary>
    /// 相关性分数
    /// </summary>
    public double RelevanceScore { get; init; }

    /// <summary>
    /// 匹配原因描述
    /// </summary>
    public string? MatchReason { get; init; }
}
