namespace Core.Memdir;

/// <summary>
/// 内存健康报告
/// </summary>
public sealed record MemoryHealthReport {
    /// <summary>
    /// 总记忆数
    /// </summary>
    public int TotalMemories { get; init; }

    /// <summary>
    /// 健康记忆数
    /// </summary>
    public int HealthyMemories { get; init; }

    /// <summary>
    /// 需要关注的记忆数
    /// </summary>
    public int NeedsAttention { get; init; }

    /// <summary>
    /// 建议归档的记忆数
    /// </summary>
    public int ShouldArchive { get; init; }

    /// <summary>
    /// 建议删除的记忆数
    /// </summary>
    public int ShouldDelete { get; init; }

    /// <summary>
    /// 平均健康分数
    /// </summary>
    public double AverageHealthScore { get; init; }

    /// <summary>
    /// 年龄分布
    /// </summary>
    public Dictionary<string, int> AgeDistribution { get; init; } = new();
}
