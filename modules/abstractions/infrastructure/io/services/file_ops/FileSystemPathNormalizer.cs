namespace IO;

/// <summary>路径规范化 — 相对路径基于文件系统当前目录解析为完整路径。</summary>
internal static class FileSystemPathNormalizer {
    internal static string Normalize(IFileSystem fs, string path) {
        if (Path.IsPathFullyQualified(path)) {
            return fs.GetFullPath(path);
        }
        return fs.GetFullPath(fs.CombinePath(fs.GetCurrentDirectory(), path));
    }
}