namespace Core.Memdir;

/// <summary>
/// 内存扫描结果
/// </summary>
public sealed record MemoryScanResult {
    /// <summary>
    /// 扫描的记忆数量
    /// </summary>
    public int TotalMemories { get; init; }

    /// <summary>
    /// 相关记忆
    /// </summary>
    public IReadOnlyList<DetailedScoredMemory> RelevantMemories { get; init; } = Array.Empty<DetailedScoredMemory>();

    /// <summary>
    /// 扫描时间
    /// </summary>
    public DateTime ScanTime { get; init; } = DateTime.UtcNow;
}
