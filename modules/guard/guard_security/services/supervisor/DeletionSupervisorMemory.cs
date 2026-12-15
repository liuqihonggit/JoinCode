namespace Core.Security.Services;

/// <summary>
/// 删除主管记忆 — 决策 JSONL + 项目备注（ADR 0214 §6）。
/// <para>全部失败静默降级：记忆不可用不能阻断审核，但必须留日志。</para>
/// </summary>
internal static class DeletionSupervisorMemory {
    private const string RootDirectory = ".jcc";
    private const string SupervisorDirectory = "supervisor";
    private const string DecisionsFileName = "deletion-decisions.jsonl";
    private const string NotesFileName = "deletion-notes.md";

    /// <summary>读取审核所需的记忆文本（最近决策 + 项目备注）。</summary>
    /// <param name="fs">文件系统；null 时返回空。</param>
    /// <param name="projectRoot">项目根；null 时返回空。</param>
    /// <param name="maxRecent">最近决策条数。</param>
    /// <param name="maxNotesChars">备注字符上限。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>可直接嵌入提示词的记忆文本。</returns>
    internal static async Task<string> ReadForPromptAsync(
        IFileSystem? fs, string? projectRoot, int maxRecent, int maxNotesChars, CancellationToken cancellationToken) {
        if (fs is null || string.IsNullOrWhiteSpace(projectRoot)) return "(无)";
        var directory = GetDirectory(projectRoot);
        var decisions = await ReadTailAsync(fs, Path.Combine(directory, DecisionsFileName), maxRecent).ConfigureAwait(false);
        var notes = await ReadTruncatedAsync(fs, Path.Combine(directory, NotesFileName), maxNotesChars).ConfigureAwait(false);
        if (decisions.Length == 0 && notes.Length == 0) return "(无)";
        var builder = new StringBuilder();
        if (decisions.Length > 0) {
            builder.AppendLine("最近决策：").AppendLine(decisions);
        }
        if (notes.Length > 0) {
            builder.AppendLine("项目备注：").AppendLine(notes);
        }
        _ = cancellationToken;
        return builder.ToString();
    }

    /// <summary>追加一条决策记录。</summary>
    internal static async Task AppendDecisionAsync(
        IFileSystem? fs, string? projectRoot, DeletionDecisionRecord record, ILogger? logger, CancellationToken cancellationToken) {
        if (fs is null || string.IsNullOrWhiteSpace(projectRoot)) return;
        try {
            var directory = GetDirectory(projectRoot);
            fs.CreateDirectory(directory);
            var line = RelaxedJsonSerializer.Serialize(record, DeletionSupervisorJsonContext.Default);
            await fs.AppendAllText(Path.Combine(directory, DecisionsFileName), line + Environment.NewLine)
                .ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            logger?.LogWarning(ex, "[DELETION-SUPERVISOR] 决策记忆写入失败");
        }
        _ = cancellationToken;
    }

    /// <summary>追加一条项目经验（去重，超限截断保留尾部）。</summary>
    internal static async Task AppendNoteAsync(
        IFileSystem? fs, string? projectRoot, string? note, int maxNotesChars, ILogger? logger, CancellationToken cancellationToken) {
        if (fs is null || string.IsNullOrWhiteSpace(projectRoot) || string.IsNullOrWhiteSpace(note)) return;
        try {
            var directory = GetDirectory(projectRoot);
            fs.CreateDirectory(directory);
            var path = Path.Combine(directory, NotesFileName);
            var existing = await ReadTruncatedAsync(fs, path, maxNotesChars).ConfigureAwait(false);
            var line = "- " + note.Trim();
            if (existing.Contains(line, StringComparison.Ordinal)) return;
            var combined = (existing.Length == 0 ? string.Empty : existing + Environment.NewLine) + line + Environment.NewLine;
            if (combined.Length > maxNotesChars) {
                combined = combined[^maxNotesChars..];
            }
            await fs.WriteAllText(path, combined).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            logger?.LogWarning(ex, "[DELETION-SUPERVISOR] 项目备注写入失败");
        }
        _ = cancellationToken;
    }

    private static string GetDirectory(string projectRoot) =>
        Path.Combine(projectRoot, RootDirectory, SupervisorDirectory);

    private static async Task<string> ReadTailAsync(IFileSystem fs, string path, int maxLines) {
        if (!fs.FileExists(path)) return string.Empty;
        try {
            var text = await fs.ReadAllText(path).ConfigureAwait(false);
            var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (lines.Length == 0) return string.Empty;
            return string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - maxLines)));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return string.Empty;
        }
    }

    private static async Task<string> ReadTruncatedAsync(IFileSystem fs, string path, int maxChars) {
        if (!fs.FileExists(path)) return string.Empty;
        try {
            var text = await fs.ReadAllText(path).ConfigureAwait(false);
            if (text.Length <= maxChars) return text.Trim();
            return text[^maxChars..].Trim();
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return string.Empty;
        }
    }
}

/// <summary>主管决策记忆条目。</summary>
internal sealed record DeletionDecisionRecord {
    /// <summary>时间。</summary>
    public DateTimeOffset Timestamp { get; init; }
    /// <summary>工具名。</summary>
    public string Tool { get; init; } = string.Empty;
    /// <summary>目标路径。</summary>
    public string Target { get; init; } = string.Empty;
    /// <summary>总字节。</summary>
    public long TotalBytes { get; init; }
    /// <summary>文件数。</summary>
    public int FileCount { get; init; }
    /// <summary>目录数。</summary>
    public int DirectoryCount { get; init; }
    /// <summary>是否编译产物。</summary>
    public bool IsBuildArtifact { get; init; }
    /// <summary>是否在项目内。</summary>
    public bool IsWithinProject { get; init; }
    /// <summary>决策时的删除开关快照。</summary>
    public string FlagsSnapshot { get; init; } = string.Empty;
    /// <summary>模型置信度（仅记录）。</summary>
    public double Confidence { get; init; }
    /// <summary>结论。</summary>
    public string Verdict { get; init; } = string.Empty;
    /// <summary>理由。</summary>
    public string Reason { get; init; } = string.Empty;
    /// <summary>项目经验。</summary>
    public string? Note { get; init; }
}

/// <summary>模型返回的决策载荷（宽容解析）。</summary>
internal sealed record DeletionSupervisorDecisionPayload {
    /// <summary>结论文本。</summary>
    public string? Verdict { get; init; }
    /// <summary>理由。</summary>
    public string? Reason { get; init; }
    /// <summary>项目经验。</summary>
    public string? Note { get; init; }
    /// <summary>置信度。</summary>
    public double Confidence { get; init; }
}

/// <summary>主管记忆与决策载荷的 JSON 序列化上下文（AOT）。</summary>
[JsonSerializable(typeof(DeletionDecisionRecord))]
[JsonSerializable(typeof(DeletionSupervisorDecisionPayload))]
internal sealed partial class DeletionSupervisorJsonContext : JsonSerializerContext;