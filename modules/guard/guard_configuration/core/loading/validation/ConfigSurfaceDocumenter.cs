namespace Core.Configuration;

/// <summary>
/// <c>~/.jcc/README.md</c> 的落盘器（DSG070 第二批）——
/// 内容唯一来源是 <see cref="ConfigSurfaceCatalog.BuildReadmeMarkdown"/>，启动 TUI 与 <c>/config check</c> 时
/// 按需刷新（内容未变不写盘）。
/// </summary>
public static class ConfigSurfaceDocumenter {
    /// <summary>自动生成文件的标记头；文件存在但不带此标记视为用户手写 README，不覆盖。</summary>
    public const string Marker = "<!-- jcc-config-map:v1";

    /// <summary>README 文件名。</summary>
    public const string ReadmeFileName = "README.md";

    /// <summary>
    /// 确保 <c>~/.jcc/README.md</c> 与代码登记表一致（缺失或过期则写；用户手写的不覆盖）。
    /// </summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="paths">路径根；默认当前 <see cref="AppDataConstants.Paths"/>。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>发生了写入返回 true。</returns>
    public static async Task<bool> EnsureReadmeAsync(
        IFileSystem fs, AppDataPaths? paths = null, CancellationToken cancellationToken = default) {
        var effectivePaths = paths ?? AppDataConstants.Paths;
        var readmePath = Path.Combine(effectivePaths.JccDirectory, ReadmeFileName);
        var content = ConfigSurfaceCatalog.BuildReadmeMarkdown();

        if (fs.FileExists(readmePath)) {
            var existing = await fs.ReadAllTextAsync(readmePath, cancellationToken).ConfigureAwait(false);
            if (string.Equals(existing, content, StringComparison.Ordinal))
                return false;
            if (!existing.StartsWith(Marker, StringComparison.Ordinal))
                return false; // 用户手写的 README 不覆盖
        }

        DirectoryHelper.EnsureDirectoryExists(fs, effectivePaths.JccDirectory);
        await fs.WriteAllTextAsync(readmePath, content, cancellationToken).ConfigureAwait(false);
        return true;
    }
}
