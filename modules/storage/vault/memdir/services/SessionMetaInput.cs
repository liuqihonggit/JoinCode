namespace Memdir.Services;

    /// <summary>BuildSessionMeta 输入聚合 — 24 个平铺参数收敛为 6 组。</summary>
    internal sealed record SessionMetaInput(
        SessionBasics Basics,
        SessionUsage Usage,
        SessionToolStats ToolStats,
        SessionGitStats GitStats,
        SessionFeatureFlags Features,
        string? FirstPrompt,
        decimal EstimatedCostUsd,
        List<DateTime> UserMessageTimestamps);

    /// <summary>
    /// 构建 InsightSessionMeta 结果 — 纯计算,集中字段映射
    /// </summary>
    internal static InsightSessionMeta BuildSessionMeta(SessionMetaInput input) {
        return new InsightSessionMeta {
            SessionId = input.Basics.SessionId,
            ProjectPath = string.Empty, // C# 端会话文件不存储项目路径
            StartTime = input.Basics.CreationTimeUtc,
            DurationMinutes = SafeRoundDuration(input.Basics.DurationMinutes),
            UserMessageCount = input.Basics.UserMessageCount,
            AssistantMessageCount = input.Basics.AssistantMessageCount,
            InputTokens = input.Usage.InputTokens,
            OutputTokens = input.Usage.OutputTokens,
            ToolCounts = input.ToolStats.ToolCounts,
            Languages = input.ToolStats.Languages,
            GitCommits = input.GitStats.GitCommits,
            GitPushes = input.GitStats.GitPushes,
            LinesAdded = input.GitStats.LinesAdded,
            LinesRemoved = input.GitStats.LinesRemoved,
            FilesModified = input.GitStats.ModifiedFiles.Count,
            UserInterruptions = input.Usage.UserInterruptions,
            ToolErrors = input.Usage.ToolErrors,
            ToolErrorCategories = input.ToolStats.ToolErrorCategories,
            UsesTaskAgent = input.Features.UsesTaskAgent,
            UsesMcp = input.Features.UsesMcp,
            UsesWebSearch = input.Features.UsesWebSearch,
            UsesWebFetch = input.Features.UsesWebFetch,
            FirstPrompt = input.FirstPrompt ?? string.Empty,
            EstimatedCostUsd = input.EstimatedCostUsd,
            UserMessageTimestamps = input.UserMessageTimestamps.ToArray(),
        };
    }

    /// <summary>
    /// 读取 JSONL 文件中的所有 TranscriptEntry
    /// </summary>
    private static async Task<List<TranscriptEntry>> ReadEntriesAsync(IFileSystem fs, string filePath, CancellationToken cancellationToken, ILogger? logger = null) {
        var entries = new List<TranscriptEntry>();

        var lines = await fs.ReadAllLinesAsync(filePath, cancellationToken).ConfigureAwait(false);

        foreach (var line in lines) {
            if (string.IsNullOrWhiteSpace(line)) continue;

            try {
                var entry = RelaxedJsonSerializer.Deserialize(line, TranscriptJsonContext.Default.TranscriptEntry);
                if (entry is not null) {
                    entries.Add(entry);
                }
            } catch (JsonException ex) {
                // 跳过格式错误的行
                logger?.LogWarning(ex, "SessionScanner: Skipping malformed JSON line");
            }
        }

        return entries;
    }

    /// <summary>
    /// 分类工具错误 — 对齐 TS extractToolStats 中的错误分类逻辑
    /// </summary>
    internal static string CategorizeToolError(string content) {
        var lower = content.ToLowerInvariant();

        if (lower.Contains("exit code")) return "Command Failed";
        if (lower.Contains("rejected") || lower.Contains("doesn't want")) return "User Rejected";
        if (lower.Contains("string to replace not found") || lower.Contains("no changes")) return "Edit Failed";
        if (lower.Contains("modified since read")) return "File Changed";
        if (lower.Contains("exceeds maximum") || lower.Contains("too large")) return "File Too Large";
        if (lower.Contains("file not found") || lower.Contains("does not exist")) return "File Not Found";

        return "Other";
    }

    /// <summary>
    /// 从工具结果中提取语言和文件统计 — 对齐 TS extractToolStats 中的语言/Git/文件统计
    /// </summary>
    internal static void ExtractLanguageAndFileStats(
        TranscriptEntry entry,
        Dictionary<string, int> languages,
        HashSet<string> modifiedFiles,
        ref int gitCommits,
        ref int gitPushes,
        ref int linesAdded,
        ref int linesRemoved) {
        var content = entry.Content;
        if (string.IsNullOrEmpty(content)) return;

        // 从内容中提取文件路径并识别语言
        foreach (var kvp in ExtensionToLanguage) {
            if (content.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase)) {
                languages.TryGetValue(kvp.Value, out var langCount);
                languages[kvp.Value] = langCount + 1;
            }
        }

        // 检测 Git 操作
        if (content.Contains("git commit", StringComparison.OrdinalIgnoreCase))
            gitCommits++;
        if (content.Contains("git push", StringComparison.OrdinalIgnoreCase))
            gitPushes++;
    }
}
