namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 元记忆固定预算契约 — 路径、字符上限与 Unicode 截断的唯一真相。
/// 提示词注入段、<c>memory_meta_write</c> 写入工具与写入防御链 <c>guard-meta-memory</c> 共用本契约，
/// 避免三处口径漂移（路径不一致或字符统计口径不一致都会让预算失效）。
/// 预算口径对齐 WorkBuddy 项目记忆索引+标题上限：默认 40,000 字符。
/// </summary>
public static class MetaMemoryContract {
    /// <summary>元记忆文件名（固定位于工作目录的 <c>{AppDataFolder}</c> 下）。</summary>
    public const string FileName = "MEMORY.md";

    /// <summary>固定字符预算参数键（<c>resources/config/feature_flags/params-storage.yaml</c>）。</summary>
    public const string MaxCharsParameterKey = "MetaMemory.MaxChars";

    /// <summary>读取固定字符预算（Unicode 标量字符数；默认 40000）。每次调用读取环境变量覆盖，便于真机验收。</summary>
    /// <returns>字符预算。</returns>
    public static int GetMaxChars() => FeatureFlagCatalog.GetInt("MetaMemory.MaxChars");

    /// <summary>解析元记忆规范路径：<c>{workingDirectory}/{AppDataFolder}/MEMORY.md</c> 的完整路径。</summary>
    /// <param name="workingDirectory">当前工作目录（不能为空）。</param>
    /// <returns>规范路径。</returns>
    public static string ResolvePath(string workingDirectory) {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        return System.IO.Path.GetFullPath(System.IO.Path.Combine(workingDirectory, AppDataConstants.AppDataFolder, FileName));
    }

    /// <summary>规范路径的展示形式（相对工作目录，统一正斜杠，如 <c>.jcc/MEMORY.md</c>）。</summary>
    /// <returns>相对路径文本。</returns>
    public static string GetDisplayPath() => $"{AppDataConstants.AppDataFolder}/{FileName}";

    /// <summary>按 Unicode 标量字符统计字符数（预算口径唯一实现；emoji 记 1 个字符，不按 UTF-16 码元或 UTF-8 字节）。</summary>
    /// <param name="content">待统计内容。</param>
    /// <returns>字符数。</returns>
    public static int CountChars(string? content) =>
        string.IsNullOrEmpty(content) ? 0 : content.EnumerateRunes().Count();

    /// <summary>判断路径是否为规范元记忆路径（规范化后比较；Windows 忽略大小写）。</summary>
    /// <param name="filePath">待判断路径（可为相对路径）。</param>
    /// <param name="workingDirectory">当前工作目录。</param>
    /// <returns>命中规范元记忆路径时返回 <see langword="true"/>。</returns>
    public static bool IsMetaMemoryPath(string? filePath, string workingDirectory) {
        if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(workingDirectory))
            return false;
        string actual;
        try {
            actual = System.IO.Path.GetFullPath(filePath);
        } catch {
            return false;
        }
        var expected = ResolvePath(workingDirectory);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(actual, expected, comparison);
    }

    /// <summary>把内容截断到不超过 <paramref name="maxChars"/> 个 Unicode 字符，不切断多字节字符或代理对。</summary>
    /// <param name="content">原始内容。</param>
    /// <param name="maxChars">字符预算（&lt;=0 时返回空串并视为截断）。</param>
    /// <param name="truncated">是否发生了截断。</param>
    /// <returns>截断后的内容。</returns>
    public static string TruncateToCharBudget(string content, int maxChars, out bool truncated) {
        truncated = false;
        if (string.IsNullOrEmpty(content)) return string.Empty;
        if (maxChars <= 0) {
            truncated = true;
            return string.Empty;
        }
        if (CountChars(content) <= maxChars) return content;

        var sb = new StringBuilder(maxChars);
        var used = 0;
        foreach (var rune in content.EnumerateRunes()) {
            if (used + 1 > maxChars) break;
            sb.Append(rune.ToString());
            used++;
        }
        truncated = true;
        return sb.ToString();
    }
}