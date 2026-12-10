namespace Core.Memdir;

/// <summary>
/// 内存清理结果
/// </summary>
public sealed partial class MemoryCleanupResult {
    /// <summary>
    /// 检查的记忆数量
    /// </summary>
    public int CheckedCount { get; set; }

    /// <summary>
    /// 归档的记忆数量
    /// </summary>
    public int ArchivedCount { get; set; }

    /// <summary>
    /// 删除的记忆数量
    /// </summary>
    public int DeletedCount { get; set; }

    /// <summary>
    /// 保留的记忆数量
    /// </summary>
    public int RetainedCount { get; set; }

    /// <summary>
    /// 被处理的记忆ID
    /// </summary>
    public List<string> ProcessedIds { get; } = new();
}
