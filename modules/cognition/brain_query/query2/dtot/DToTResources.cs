namespace Core.Query.DToT;

/// <summary>
/// D-ToT 内嵌资源读取 — 状态机图、文案、关键词共用同一套「内嵌 + 外部同名覆盖」规则。
/// <para>
/// 外部目录由 <c>JCC_DTOT_DIR</c> 指定；同名文件存在即整体覆盖内嵌版本（与提示词加载器同构）。
/// </para>
/// </summary>
internal static class DToTResources {
    /// <summary>内嵌资源前缀。</summary>
    public const string Prefix = "JoinCode.DToT.";

    /// <summary>读取内嵌 yml 全文。</summary>
    /// <param name="assembly">资源所在程序集。</param>
    /// <param name="fileName">不含扩展名的文件名。</param>
    /// <returns>文件全文。</returns>
    public static string ReadEmbedded(Assembly assembly, string fileName) {
        var resourceName = Prefix + fileName + ".yml";
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"[DTOT-RESOURCE-MISSING] 未找到内嵌资源 '{resourceName}'；检查 Abstractions.Primitives.Utils.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>读取文件全文（经 <see cref="IFileSystem"/>，遵守 JCC9001）。</summary>
    public static string ReadFile(IFileSystem fileSystem, string path) {
        using var stream = fileSystem.OpenRead(path);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// 解析资源文本：外部目录存在同名文件时用外部，否则用内嵌。
    /// </summary>
    /// <param name="fileSystem">文件系统抽象。</param>
    /// <param name="externalDirectory">外部目录；为空表示只用内嵌。</param>
    /// <param name="fileName">不含扩展名的文件名。</param>
    /// <param name="text">解析用全文。</param>
    /// <returns>来源标识（错误定位与覆盖日志用）。</returns>
    public static string Resolve(IFileSystem fileSystem, string? externalDirectory, string fileName, out string text) {
        var assembly = typeof(SimpleYaml).Assembly;
        if (!string.IsNullOrWhiteSpace(externalDirectory)) {
            var path = fileSystem.CombinePath(externalDirectory, fileName + ".yml");
            if (fileSystem.FileExists(path)) {
                text = ReadFile(fileSystem, path);
                return path;
            }
        }

        text = ReadEmbedded(assembly, fileName);
        return $"embedded:{Prefix}{fileName}.yml";
    }
}
