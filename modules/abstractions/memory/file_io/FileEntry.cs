namespace JoinCode.Abstractions.Interfaces;

public sealed record FileEntry {
    /// <summary>获取文件名。</summary>
    public required string Name { get; init; }
    /// <summary>获取完整路径。</summary>
    public required string FullPath { get; init; }
    /// <summary>获取文件大小（字节）。</summary>
    public required long Size { get; init; }
    /// <summary>获取最后修改时间。</summary>
    public required DateTime LastModified { get; init; }
}
