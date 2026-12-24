namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 元记忆固定预算契约 — 路径、字符上限与 Unicode 截断的唯一真相。
/// 提示词注入段、<c>memory_meta_write</c> 写入工具与写入防御链 <c>guard-meta-memory</c> 共用本契约，
/// 避免三处口径漂移（路径不一致或字符统计口径不一致都会让预算失效）。
/// 预算口径对齐 WorkBuddy 项目记忆索引+标题上限：默认 40,000 字符。
/// </summary>
public static partial class MetaMemoryContract {
    /// <summary>元记忆文件名（固定位于工作目录的 <c>{AppDataFolder}</c> 下；ADR 0247 遗留扁平路径）。</summary>
    public const string FileName = "MEMORY.md";

    /// <summary>项目记忆目录名（位于 <c>{AppDataFolder}</c> 下，ADR 0249 索引+主题分层规范目录）。</summary>
    public const string MemoryDirectoryName = "memory";

    /// <summary>主题归档子目录名（位于项目记忆目录下）。</summary>
    public const string ArchiveDirectoryName = "archive";

    /// <summary>固定字符预算参数键（<c>resources/config/feature_flags/params-storage.yaml</c>）。</summary>
    public const string MaxCharsParameterKey = "MetaMemory.MaxChars";

    /// <summary>索引软提醒行数参数键（默认 200 行）。</summary>
    public const string SoftMaxLinesParameterKey = "MetaMemory.SoftMaxLines";

    /// <summary>索引软提醒字节参数键（默认 25600 UTF-8 字节）。</summary>
    public const string SoftMaxBytesParameterKey = "MetaMemory.SoftMaxBytes";

    /// <summary>读取固定字符预算（Unicode 标量字符数；默认 40000）。每次调用读取环境变量覆盖，便于真机验收。</summary>
    /// <returns>字符预算。</returns>
    public static int GetMaxChars() => FeatureFlagCatalog.GetInt("MetaMemory.MaxChars");

    /// <summary>读取索引软提醒行数上限（默认 200）。</summary>
    /// <returns>行数阈值。</returns>
    public static int GetSoftMaxLines() => FeatureFlagCatalog.GetInt("MetaMemory.SoftMaxLines");

    /// <summary>读取索引软提醒 UTF-8 字节上限（默认 25600）。</summary>
    /// <returns>字节阈值。</returns>
    public static int GetSoftMaxBytes() => FeatureFlagCatalog.GetInt("MetaMemory.SoftMaxBytes");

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

    /// <summary>解析项目记忆目录：<c>{workingDirectory}/{AppDataFolder}/memory</c>。</summary>
    /// <param name="workingDirectory">当前工作目录（不能为空）。</param>
    /// <returns>项目记忆目录完整路径。</returns>
    public static string ResolveMemoryDirectory(string workingDirectory) {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        return System.IO.Path.GetFullPath(System.IO.Path.Combine(workingDirectory, AppDataConstants.AppDataFolder, MemoryDirectoryName));
    }

    /// <summary>解析项目记忆索引路径：<c>{workingDirectory}/{AppDataFolder}/memory/MEMORY.md</c>。</summary>
    /// <param name="workingDirectory">当前工作目录（不能为空）。</param>
    /// <returns>索引文件完整路径。</returns>
    public static string ResolveIndexPath(string workingDirectory) =>
        System.IO.Path.Combine(ResolveMemoryDirectory(workingDirectory), FileName);

    /// <summary>解析主题归档目录：<c>{workingDirectory}/{AppDataFolder}/memory/archive</c>。</summary>
    /// <param name="workingDirectory">当前工作目录（不能为空）。</param>
    /// <returns>归档目录完整路径。</returns>
    public static string ResolveArchiveDirectory(string workingDirectory) =>
        System.IO.Path.Combine(ResolveMemoryDirectory(workingDirectory), ArchiveDirectoryName);

    /// <summary>解析主题正文路径：<c>{workingDirectory}/{AppDataFolder}/memory/{slug}.md</c>。</summary>
    /// <param name="workingDirectory">当前工作目录。</param>
    /// <param name="slug">已规范化的主题 slug。</param>
    /// <returns>主题文件完整路径；slug 非法时抛 <see cref="ArgumentException"/>。</returns>
    public static string ResolveTopicPath(string workingDirectory, string slug) {
        var normalized = NormalizeSlug(slug) ?? throw new ArgumentException($"非法主题 slug：{slug}", nameof(slug));
        return System.IO.Path.Combine(ResolveMemoryDirectory(workingDirectory), $"{normalized}.md");
    }

    /// <summary>解析主题归档目标路径：<c>.jcc/memory/archive/{slug}.{timestamp}.md</c>。</summary>
    /// <param name="workingDirectory">当前工作目录。</param>
    /// <param name="slug">已规范化的主题 slug。</param>
    /// <param name="timestamp">UTC 时间戳文本（由调用方格式化，仅保留数字与 T/Z）。</param>
    /// <returns>归档文件完整路径。</returns>
    public static string ResolveArchivePath(string workingDirectory, string slug, string timestamp) {
        var normalized = NormalizeSlug(slug) ?? throw new ArgumentException($"非法主题 slug：{slug}", nameof(slug));
        var safeTimestamp = string.IsNullOrWhiteSpace(timestamp) ? "unknown" : timestamp;
        return System.IO.Path.Combine(ResolveArchiveDirectory(workingDirectory), $"{normalized}.{safeTimestamp}.md");
    }

    /// <summary>项目记忆目录展示路径（<c>.jcc/memory</c>）。</summary>
    public static string GetMemoryDirectoryDisplayPath() => $"{AppDataConstants.AppDataFolder}/{MemoryDirectoryName}";

    /// <summary>项目记忆索引展示路径（<c>.jcc/memory/MEMORY.md</c>）。</summary>
    public static string GetIndexDisplayPath() => $"{GetMemoryDirectoryDisplayPath()}/{FileName}";

    /// <summary>主题文件展示路径（<c>.jcc/memory/{slug}.md</c>）。</summary>
    /// <param name="slug">主题 slug。</param>
    /// <returns>相对展示路径。</returns>
    public static string GetTopicDisplayPath(string slug) => $"{GetMemoryDirectoryDisplayPath()}/{slug}.md";

    /// <summary>按 Unicode 标量字符统计字符数（预算口径唯一实现；emoji 记 1 个字符，不按 UTF-16 码元或 UTF-8 字节）。</summary>
    /// <param name="content">待统计内容。</param>
    /// <returns>字符数。</returns>
    public static int CountChars(string? content) =>
        string.IsNullOrEmpty(content) ? 0 : content.EnumerateRunes().Count();

    /// <summary>统计行数（按换行符拆分，忽略末尾空行；空内容计 0 行）。</summary>
    /// <param name="content">待统计内容。</param>
    /// <returns>行数。</returns>
    public static int CountLines(string? content) {
        if (string.IsNullOrEmpty(content)) return 0;
        var lines = 1;
        var lastNonNewline = false;
        foreach (var ch in content) {
            if (ch == '\n') {
                if (lastNonNewline) lines++;
                lastNonNewline = false;
            } else if (ch != '\r') {
                lastNonNewline = true;
            }
        }
        return lastNonNewline ? lines : Math.Max(0, lines - 1);
    }

    /// <summary>统计 UTF-8 字节数（软提醒口径）。</summary>
    /// <param name="content">待统计内容。</param>
    /// <returns>字节数。</returns>
    public static int CountUtf8Bytes(string? content) =>
        string.IsNullOrEmpty(content) ? 0 : Encoding.UTF8.GetByteCount(content);

    /// <summary>判断路径是否为 ADR 0247 遗留扁平元记忆路径（规范化后比较；Windows 忽略大小写）。</summary>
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
        return PathEquals(actual, expected);
    }

    /// <summary>判断路径是否为项目记忆索引文件 <c>.jcc/memory/MEMORY.md</c>。</summary>
    public static bool IsIndexPath(string? filePath, string workingDirectory) {
        if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(workingDirectory))
            return false;
        string actual;
        try {
            actual = System.IO.Path.GetFullPath(filePath);
        } catch {
            return false;
        }
        return PathEquals(actual, ResolveIndexPath(workingDirectory));
    }

    /// <summary>判断路径是否为项目记忆目录顶格主题文件 <c>.jcc/memory/&lt;slug&gt;.md</c>（排除索引）。</summary>
    public static bool IsTopicPath(string? filePath, string workingDirectory) {
        if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(workingDirectory))
            return false;
        string actual;
        string root;
        try {
            actual = System.IO.Path.GetFullPath(filePath);
            root = ResolveMemoryDirectory(workingDirectory);
        } catch {
            return false;
        }
        if (!actual.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return false;
        var dir = System.IO.Path.GetDirectoryName(actual);
        if (dir is null || !PathEquals(dir, root)) return false;
        return !PathEquals(actual, ResolveIndexPath(workingDirectory));
    }

    /// <summary>判断路径是否位于项目记忆目录内（含索引、主题、归档，仅限 .md 文件）。</summary>
    public static bool IsMemoryDirectoryMarkdownPath(string? filePath, string workingDirectory) {
        if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(workingDirectory))
            return false;
        string actual;
        string root;
        try {
            actual = System.IO.Path.GetFullPath(filePath);
            root = ResolveMemoryDirectory(workingDirectory);
        } catch {
            return false;
        }
        if (!actual.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return false;
        return actual.StartsWith(root + System.IO.Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>判断路径是否受元记忆写入防御链保护（遗留扁平、索引、主题、归档均为 true）。</summary>
    public static bool IsGuardedMetaMemoryPath(string? filePath, string workingDirectory) =>
        IsMetaMemoryPath(filePath, workingDirectory) || IsMemoryDirectoryMarkdownPath(filePath, workingDirectory);

    /// <summary>规范化主题 slug：小写 ASCII 字母/数字/-/_，1~64 字符，禁止路径分隔符与保留名 memory。</summary>
    /// <param name="slug">原始 slug。</param>
    /// <returns>规范化 slug；非法时返回 <see langword="null"/>。</returns>
    public static string? NormalizeSlug(string? slug) {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        var normalized = slug.Trim().ToLowerInvariant();
        if (normalized.Length is < 1 or > 64) return null;
        if (normalized is "memory" or "archive") return null;
        if (normalized[0] == '-' || normalized[0] == '_') return null;
        foreach (var ch in normalized) {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_') continue;
            return null;
        }
        return normalized;
    }

    /// <summary>规范化、压平并截断标题（最多 80 字符）。</summary>
    public static string? NormalizeTitle(string? title) => NormalizeInline(title, 80);

    /// <summary>规范化、压平并截断一行摘要（最多 140 字符）。</summary>
    public static string? NormalizeSummary(string? summary) => NormalizeInline(summary, 140);

    /// <summary>规范化记忆类型（仅 user/feedback/project/reference，其余回退 project）。</summary>
    public static string NormalizeTopicType(string? type) {
        var normalized = type?.Trim().ToLowerInvariant();
        return normalized is "user" or "feedback" or "project" or "reference" ? normalized : "project";
    }

    private static string? NormalizeInline(string? value, int maxChars) {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var sb = new StringBuilder();
        var lastWasSpace = false;
        foreach (var ch in value.Trim()) {
            if (char.IsWhiteSpace(ch)) {
                if (!lastWasSpace) sb.Append(' ');
                lastWasSpace = true;
                continue;
            }
            sb.Append(ch);
            lastWasSpace = false;
        }
        var text = sb.ToString();
        if (text.Length == 0) return null;
        var truncated = TruncateToCharBudget(text, maxChars, out _);
        return truncated.TrimEnd();
    }

    /// <summary>渲染索引条目行：<c>- [标题](slug.md) - 一行摘要</c>。</summary>
    public static string BuildIndexLine(string slug, string title, string summary) =>
        $"- [{title}]({slug}.md) - {summary}";

    /// <summary>解析索引条目行；非条目行返回 null。</summary>
    /// <param name="line">索引单行。</param>
    /// <param name="workingDirectory">保留参数（未来用于相对路径解析，当前未使用）。</param>
    /// <returns>解析结果。</returns>
    public static MetaMemoryIndexEntry? ParseIndexLine(string? line, string? workingDirectory = null) {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var match = IndexLineRegex().Match(line.Trim());
        if (!match.Success) return null;
        var slug = NormalizeSlug(match.Groups["slug"].Value);
        if (slug is null) return null;
        var title = NormalizeTitle(match.Groups["title"].Value);
        var summary = NormalizeSummary(match.Groups["summary"].Value);
        if (title is null || summary is null) return null;
        return new MetaMemoryIndexEntry(slug, title, summary, BuildIndexLine(slug, title, summary));
    }

    /// <summary>在索引正文中新增或替换指定 slug 的条目，保留其它行顺序，新条目追加到末尾。</summary>
    /// <param name="existingIndex">现有索引正文。</param>
    /// <param name="slug">规范化 slug。</param>
    /// <param name="title">标题。</param>
    /// <param name="summary">摘要。</param>
    /// <returns>新的索引正文。</returns>
    public static string UpsertIndexLine(string? existingIndex, string slug, string title, string summary) {
        var newLine = BuildIndexLine(slug, title, summary);
        var lines = new List<string>();
        var replaced = false;
        foreach (var raw in (existingIndex ?? string.Empty).Split('\n')) {
            var line = raw.TrimEnd('\r').TrimEnd();
            if (string.IsNullOrWhiteSpace(line)) continue;
            var entry = ParseIndexLine(line);
            if (entry is not null && string.Equals(entry.Slug, slug, StringComparison.OrdinalIgnoreCase)) {
                if (!replaced) {
                    lines.Add(newLine);
                    replaced = true;
                }
                continue;
            }
            lines.Add(line);
        }
        if (!replaced) lines.Add(newLine);
        return string.Join("\n", lines);
    }

    /// <summary>从索引正文中移除指定 slug 的条目。</summary>
    public static string RemoveIndexLine(string? existingIndex, string slug) {
        var lines = new List<string>();
        foreach (var raw in (existingIndex ?? string.Empty).Split('\n')) {
            var line = raw.TrimEnd('\r').TrimEnd();
            if (string.IsNullOrWhiteSpace(line)) continue;
            var entry = ParseIndexLine(line);
            if (entry is not null && string.Equals(entry.Slug, slug, StringComparison.OrdinalIgnoreCase)) continue;
            lines.Add(line);
        }
        return string.Join("\n", lines);
    }

    /// <summary>从索引正文解析全部主题 slug（用于清单与归档定位）。</summary>
    public static IReadOnlyList<MetaMemoryIndexEntry> ParseIndexEntries(string? existingIndex) {
        var entries = new List<MetaMemoryIndexEntry>();
        foreach (var raw in (existingIndex ?? string.Empty).Split('\n')) {
            var entry = ParseIndexLine(raw);
            if (entry is not null) entries.Add(entry);
        }
        return entries;
    }

    /// <summary>渲染主题正文文件（frontmatter + 正文）。</summary>
    public static string BuildTopicDocument(string title, string summary, string type, DateTimeOffset modifiedUtc, string content) {
        var normalizedTitle = NormalizeTitle(title) ?? throw new ArgumentException("主题标题不能为空", nameof(title));
        var normalizedSummary = NormalizeSummary(summary) ?? throw new ArgumentException("主题摘要不能为空", nameof(summary));
        var normalizedType = NormalizeTopicType(type);
        var body = (content ?? string.Empty).Trim();
        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.Append("name: ").AppendLine(normalizedTitle);
        sb.Append("description: ").AppendLine(normalizedSummary);
        sb.Append("type: ").AppendLine(normalizedType);
        sb.Append("modified: ").AppendLine(modifiedUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        sb.AppendLine("---");
        sb.AppendLine();
        sb.Append(body);
        return sb.ToString();
    }

    private static bool PathEquals(string a, string b) =>
        string.Equals(a, b, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    [GeneratedRegex(@"^-\s*\[(?<title>[^\]]+)\]\((?<slug>[^)]+)\.md\)\s*[-—–]\s*(?<summary>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex IndexLineRegex();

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

/// <summary>项目记忆索引条目。</summary>
/// <param name="Slug">主题 slug。</param>
/// <param name="Title">标题。</param>
/// <param name="Summary">一行摘要。</param>
/// <param name="Line">规范化后的索引行。</param>
public sealed record MetaMemoryIndexEntry(string Slug, string Title, string Summary, string Line);