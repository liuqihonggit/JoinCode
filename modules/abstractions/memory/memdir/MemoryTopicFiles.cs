namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 项目记忆索引与主题文件读写原语 — ADR 0249 唯一文件 IO 实现。
/// 索引固定为 <c>.jcc/memory/MEMORY.md</c>，主题为 <c>.jcc/memory/&lt;slug&gt;.md</c>，归档为 <c>.jcc/memory/archive/</c>。
/// </summary>
public static class MemoryTopicFiles {
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>索引读取结果。</summary>
    /// <param name="Content">索引正文；索引缺失且存在遗留扁平元记忆时为旧扁平正文。</param>
    /// <param name="FromLegacyFlat">是否来自旧扁平 <c>.jcc/MEMORY.md</c> 兜底。</param>
    /// <param name="IndexExists">索引文件 <c>.jcc/memory/MEMORY.md</c> 是否存在。</param>
    public sealed record IndexReadResult(string Content, bool FromLegacyFlat, bool IndexExists);

    /// <summary>主题写入结果。</summary>
    public sealed record TopicWriteResult(
        bool Success,
        string? TopicPath,
        string? IndexPath,
        int TopicChars,
        int IndexChars,
        int MaxChars,
        int IndexLines,
        int IndexBytes,
        bool SoftLimitExceeded,
        string Message);

    /// <summary>读取项目记忆索引（不写盘）。索引不存在时回退读取旧扁平 <c>.jcc/MEMORY.md</c>，供迁移前兼容展示。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="workingDirectory">工作目录。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<IndexReadResult> ReadIndexAsync(IFileSystem fs, string workingDirectory, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(fs);
        var indexPath = MetaMemoryContract.ResolveIndexPath(workingDirectory);
        if (fs.FileExists(indexPath)) {
            var index = await fs.ReadAllTextAsync(indexPath, ct).ConfigureAwait(false);
            return new IndexReadResult(index, false, true);
        }
        var legacyPath = MetaMemoryContract.ResolvePath(workingDirectory);
        if (fs.FileExists(legacyPath)) {
            var legacy = await fs.ReadAllTextAsync(legacyPath, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(legacy))
                return new IndexReadResult(legacy, true, false);
        }
        return new IndexReadResult(string.Empty, false, false);
    }

    /// <summary>读取主题清单（索引条目 + 目录内未登记文件的并集），用于提取子代理提示词。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="workingDirectory">工作目录。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<string> BuildTopicManifestAsync(IFileSystem fs, string workingDirectory, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(fs);
        var index = await ReadIndexAsync(fs, workingDirectory, ct).ConfigureAwait(false);
        var entries = MetaMemoryContract.ParseIndexEntries(index.Content)
            .ToDictionary(e => e.Slug, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lines = new List<string>();
        foreach (var entry in entries.Values) {
            seen.Add(entry.Slug);
            lines.Add($"- {entry.Slug}.md — {entry.Title}: {entry.Summary}");
        }
        var directory = MetaMemoryContract.ResolveMemoryDirectory(workingDirectory);
        if (fs.DirectoryExists(directory)) {
            foreach (var file in fs.GetFiles(directory, "*.md", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.OrdinalIgnoreCase)) {
                var slug = System.IO.Path.GetFileNameWithoutExtension(file);
                if (string.Equals(slug, "MEMORY", StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add(slug)) continue;
                lines.Add($"- {slug}.md — （未登记索引）");
            }
        }
        if (index.FromLegacyFlat)
            lines.Add("- legacy-core.md — 旧版 .jcc/MEMORY.md 迁移目标（尚未迁移）");
        return lines.Count == 0 ? "（当前没有主题文件）" : string.Join("\n", lines);
    }

    /// <summary>读取全部主题正文拼接（供 Dream 整合输入）；按 <paramref name="maxChars"/> 截断。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="workingDirectory">工作目录。</param>
    /// <param name="maxChars">最多读取的字符数。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<string> ReadAllTopicsAsync(IFileSystem fs, string workingDirectory, int maxChars, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(fs);
        var index = await ReadIndexAsync(fs, workingDirectory, ct).ConfigureAwait(false);
        if (index.FromLegacyFlat) return index.Content;
        var sb = new StringBuilder();
        var directory = MetaMemoryContract.ResolveMemoryDirectory(workingDirectory);
        if (!fs.DirectoryExists(directory)) return string.Empty;
        var files = fs.GetFiles(directory, "*.md", SearchOption.TopDirectoryOnly)
            .Where(p => !string.Equals(System.IO.Path.GetFileName(p), MetaMemoryContract.FileName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
        foreach (var file in files) {
            var slug = System.IO.Path.GetFileNameWithoutExtension(file);
            var content = await fs.ReadAllTextAsync(file, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(content)) continue;
            sb.Append("## ").Append(slug).AppendLine();
            sb.AppendLine(content.Trim());
            sb.AppendLine();
            if (MetaMemoryContract.CountChars(sb.ToString()) >= maxChars) break;
        }
        var text = sb.ToString().Trim();
        if (MetaMemoryContract.CountChars(text) <= maxChars) return text;
        return MetaMemoryContract.TruncateToCharBudget(text, maxChars, out _);
    }

    /// <summary>写入或更新主题文件并重建索引；索引超字符预算时主题与索引均不落盘。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="workingDirectory">工作目录。</param>
    /// <param name="slug">主题 slug。</param>
    /// <param name="title">标题。</param>
    /// <param name="summary">一行摘要。</param>
    /// <param name="type">记忆类型（user/feedback/project/reference）。</param>
    /// <param name="content">主题正文。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<TopicWriteResult> WriteTopicAsync(
        IFileSystem fs,
        string workingDirectory,
        string? slug,
        string? title,
        string? summary,
        string? type,
        string? content,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(fs);
        var maxChars = MetaMemoryContract.GetMaxChars();
        var normalizedSlug = MetaMemoryContract.NormalizeSlug(slug);
        if (normalizedSlug is null)
            return Fail("主题写入失败：slug 只能由小写 ASCII 字母、数字、-、_ 组成（1~64 字符，不能以 -/_ 开头，不能是 memory/archive）；未写入任何内容。", maxChars);
        var normalizedTitle = MetaMemoryContract.NormalizeTitle(title);
        if (normalizedTitle is null)
            return Fail("主题写入失败：title 不能为空（最多 80 字符）；未写入任何内容。", maxChars);
        var normalizedSummary = MetaMemoryContract.NormalizeSummary(summary);
        if (normalizedSummary is null)
            return Fail("主题写入失败：summary 不能为空（最多 140 字符，索引一行以它作为钩子）；未写入任何内容。", maxChars);
        var body = (content ?? string.Empty).Trim();
        if (body.Length == 0)
            return Fail("主题写入失败：content 不能为空；未写入任何内容。", maxChars);
        var topicChars = MetaMemoryContract.CountChars(body);
        if (topicChars > maxChars) {
            return Fail($"主题写入失败：正文 {topicChars} 字符，超过单主题上限 {maxChars} 字符（超出 {topicChars - maxChars} 字符）；未写入任何内容。请拆成多个主题或精简正文。", maxChars);
        }

        var directory = MetaMemoryContract.ResolveMemoryDirectory(workingDirectory);
        var indexPath = MetaMemoryContract.ResolveIndexPath(workingDirectory);
        var topicPath = MetaMemoryContract.ResolveTopicPath(workingDirectory, normalizedSlug);
        if (!fs.DirectoryExists(directory)) fs.CreateDirectory(directory);

        var indexRead = await ReadIndexAsync(fs, workingDirectory, ct).ConfigureAwait(false);
        var (baseIndex, migrated) = await PrepareBaseIndexAsync(fs, workingDirectory, indexRead, ct).ConfigureAwait(false);

        var updatedIndex = MetaMemoryContract.UpsertIndexLine(baseIndex, normalizedSlug, normalizedTitle, normalizedSummary);
        var indexChars = MetaMemoryContract.CountChars(updatedIndex);
        if (indexChars > maxChars) {
            var currentChars = MetaMemoryContract.CountChars(baseIndex);
            var blocked = $"索引写入失败：重建后索引 {indexChars} 字符，超过固定预算 {maxChars} 字符（超出 {indexChars - maxChars} 字符）；未写入主题与索引。请归档旧主题或缩短标题/摘要。当前索引 {currentChars}/{maxChars} 字符。";
            return Fail(blocked, maxChars, currentChars);
        }

        var document = MetaMemoryContract.BuildTopicDocument(normalizedTitle, normalizedSummary, type ?? "project", DateTimeOffset.UtcNow, body);
        await fs.WriteAllTextAsync(topicPath, document, Utf8NoBom, ct).ConfigureAwait(false);
        await fs.WriteAllTextAsync(indexPath, updatedIndex, Utf8NoBom, ct).ConfigureAwait(false);
        await MemoryTimestampLedger.TryRecordAsync(fs, workingDirectory, topicPath, "topic", ct: ct).ConfigureAwait(false);
        await MemoryTimestampLedger.TryRecordAsync(fs, workingDirectory, indexPath, "index", ct: ct).ConfigureAwait(false);

        var lines = MetaMemoryContract.CountLines(updatedIndex);
        var bytes = MetaMemoryContract.CountUtf8Bytes(updatedIndex);
        var softLines = MetaMemoryContract.GetSoftMaxLines();
        var softBytes = MetaMemoryContract.GetSoftMaxBytes();
        var softExceeded = lines > softLines || bytes > softBytes;
        var message = $"主题记忆已写入：{MetaMemoryContract.GetTopicDisplayPath(normalizedSlug)}（正文 {topicChars}/{maxChars} 字符）；索引 {lines} 行 / {bytes} 字节 / {indexChars}/{maxChars} 字符。";
        if (migrated) message += " 已把旧版 .jcc/MEMORY.md 迁移为 legacy-core 主题（旧文件保留）。";
        if (softExceeded) message += $" [软提醒] 索引超过建议上限（{softLines} 行 / {softBytes} 字节），建议精简标题摘要或归档旧主题。";
        return new TopicWriteResult(true, topicPath, indexPath, topicChars, indexChars, maxChars, lines, bytes, softExceeded, message);
    }

    /// <summary>归档主题：移动到 <c>.jcc/memory/archive/</c> 并从索引移除；不删除文件。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="workingDirectory">工作目录。</param>
    /// <param name="slug">主题 slug。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<TopicWriteResult> ArchiveTopicAsync(IFileSystem fs, string workingDirectory, string? slug, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(fs);
        var maxChars = MetaMemoryContract.GetMaxChars();
        var normalizedSlug = MetaMemoryContract.NormalizeSlug(slug);
        if (normalizedSlug is null)
            return Fail("主题归档失败：slug 非法；未做任何修改。", maxChars);
        var topicPath = MetaMemoryContract.ResolveTopicPath(workingDirectory, normalizedSlug);
        if (!fs.FileExists(topicPath))
            return Fail($"主题归档失败：{MetaMemoryContract.GetTopicDisplayPath(normalizedSlug)} 不存在；未做任何修改。", maxChars);

        var archiveDir = MetaMemoryContract.ResolveArchiveDirectory(workingDirectory);
        if (!fs.DirectoryExists(archiveDir)) fs.CreateDirectory(archiveDir);
        var timestamp = DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture);
        var archivePath = MetaMemoryContract.ResolveArchivePath(workingDirectory, normalizedSlug, timestamp);
        fs.MoveFile(topicPath, archivePath, overwrite: true);

        var indexRead = await ReadIndexAsync(fs, workingDirectory, ct).ConfigureAwait(false);
        var updatedIndex = MetaMemoryContract.RemoveIndexLine(indexRead.Content, normalizedSlug);
        var indexPath = MetaMemoryContract.ResolveIndexPath(workingDirectory);
        await fs.WriteAllTextAsync(indexPath, updatedIndex, Utf8NoBom, ct).ConfigureAwait(false);

        var lines = MetaMemoryContract.CountLines(updatedIndex);
        var bytes = MetaMemoryContract.CountUtf8Bytes(updatedIndex);
        var indexChars = MetaMemoryContract.CountChars(updatedIndex);
        var softLines = MetaMemoryContract.GetSoftMaxLines();
        var softBytes = MetaMemoryContract.GetSoftMaxBytes();
        var softExceeded = lines > softLines || bytes > softBytes;
        var message = $"主题已归档：{MetaMemoryContract.GetTopicDisplayPath(normalizedSlug)} → {MetaMemoryContract.GetMemoryDirectoryDisplayPath()}/{MetaMemoryContract.ArchiveDirectoryName}/{System.IO.Path.GetFileName(archivePath)}；索引 {lines} 行 / {indexChars}/{maxChars} 字符。";
        return new TopicWriteResult(true, archivePath, indexPath, 0, indexChars, maxChars, lines, bytes, softExceeded, message);
    }

    private static async Task<(string BaseIndex, bool Migrated)> PrepareBaseIndexAsync(
        IFileSystem fs,
        string workingDirectory,
        IndexReadResult indexRead,
        CancellationToken ct) {
        if (indexRead.IndexExists || !indexRead.FromLegacyFlat)
            return (indexRead.Content, false);
        const string legacySlug = "legacy-core";
        const string legacyTitle = "旧版项目元记忆";
        const string legacySummary = "从旧版 .jcc/MEMORY.md 迁移的既有结论";
        var legacyPath = MetaMemoryContract.ResolveTopicPath(workingDirectory, legacySlug);
        var legacyDoc = MetaMemoryContract.BuildTopicDocument(legacyTitle, legacySummary, "project", DateTimeOffset.UtcNow, indexRead.Content.Trim());
        await fs.WriteAllTextAsync(legacyPath, legacyDoc, Utf8NoBom, ct).ConfigureAwait(false);
        return (MetaMemoryContract.UpsertIndexLine(string.Empty, legacySlug, legacyTitle, legacySummary), true);
    }

    private static TopicWriteResult Fail(string message, int maxChars, int indexChars = 0) =>
        new(false, null, null, 0, indexChars, maxChars, 0, 0, false, message);
}