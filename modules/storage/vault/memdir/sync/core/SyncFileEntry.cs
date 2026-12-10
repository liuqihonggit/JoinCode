namespace Memdir.Sync;

/// <summary>
/// 同步文件条目 — 描述文件路径、内容哈希、最后修改时间与来源(本地/远程)。
/// </summary>
public sealed partial class SyncFileEntry {
    /// <summary>文件路径。</summary>
    public required string FilePath { get; init; }
    /// <summary>内容哈希。</summary>
    public required string ContentHash { get; init; }
    /// <summary>最后修改时间。</summary>
    public required DateTime LastModified { get; init; }
    /// <summary>来源标识(local/remote)。</summary>
    public required string Source { get; init; }
}
