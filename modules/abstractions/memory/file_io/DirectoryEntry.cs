namespace JoinCode.Abstractions.Interfaces;

public sealed record DirectoryEntry {
    /// <summary>获取目录名。</summary>
    public required string Name { get; init; }
    /// <summary>获取完整路径。</summary>
    public required string FullPath { get; init; }
    /// <summary>获取最后修改时间。</summary>
    public required DateTime LastModified { get; init; }
}
