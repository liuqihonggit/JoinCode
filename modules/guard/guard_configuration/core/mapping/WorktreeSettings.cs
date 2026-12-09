namespace Core.Configuration;

/// <summary>
/// Worktree 配置 — 对齐 TS 版 worktree
/// </summary>
public sealed class WorktreeSettings {
    /// <summary>需要符号链接到新 worktree 的目录列表</summary>
    [JsonPropertyName("symlinkDirectories")]
    public List<string> SymlinkDirectories { get; init; } = [];

    /// <summary>稀疏检出的路径列表</summary>
    [JsonPropertyName("sparsePaths")]
    public List<string> SparsePaths { get; init; } = [];
}
