namespace Memdir.Services;

/// <summary>
/// 会话扫描器 — 扫描 ~/.jcc/sessions/ 下所有 .json 会话文件，提取洞察元数据
/// 对齐 TS insights.ts scanAllSessions + logToSessionMeta + extractToolStats
/// </summary>
public sealed partial class SessionScanner : ServiceEntity, IInsightSessionScanner {
    private readonly string _sessionsDirectory;
    private readonly ILogger<SessionScanner>? _logger;
    private readonly IFileSystem _fs;

    /// <summary>文件扩展名到语言名的映射 — 委托 LanguageMapCatalog 单一数据源</summary>
    private static readonly IReadOnlyDictionary<string, string> ExtensionToLanguage = LanguageMapCatalog.ExtensionToLanguage;

    /// <summary>按扩展名第二个字符(a-z)分桶(从 LanguageMapCatalog 派生), 用于单次扫描 '.' 位置匹配扩展名</summary>
    private static readonly (string Extension, string Language, int Bit)[][] ExtensionsByLetter = BuildExtensionsByLetter();
    private static readonly int AllExtensionBits = (1 << LanguageMapCatalog.ExtensionToLanguage.Count) - 1;

    private static (string Extension, string Language, int Bit)[][] BuildExtensionsByLetter() {
        var buckets = new List<(string Extension, string Language, int Bit)>?[26];
        var bit = 0;
        foreach (var kv in LanguageMapCatalog.ExtensionToLanguage) {
            if (kv.Key.Length <= 1) continue;
            var idx = char.ToLowerInvariant(kv.Key[1]) - 'a';
            if ((uint)idx >= 26) {
                bit++;
                continue;
            }
            (buckets[idx] ??= new List<(string Extension, string Language, int Bit)>(2)).Add((kv.Key, kv.Value, bit++));
        }
        var result = new (string Extension, string Language, int Bit)[26][];
        for (var i = 0; i < result.Length; i++) {
            result[i] = buckets[i]?.ToArray() ?? [];
        }
        return result;
    }

    /// <summary>
    /// 创建会话扫描器实例
    /// </summary>
    /// <param name="fs">文件系统抽象</param>
    /// <param name="sessionsDirectory">会话文件目录路径,默认为 ~/.jcc/sessions/</param>
    /// <param name="logger">可选的日志记录器</param>
    public SessionScanner(IFileSystem fs, string? sessionsDirectory = null, ILogger<SessionScanner>? logger = null) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _sessionsDirectory = sessionsDirectory
            ?? Path.Combine(
                AppDataConstants.Paths.JccDirectory,
                AppDataConstants.SessionsFolderName);
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InsightSessionMeta>> ScanAllSessionsAsync(CancellationToken cancellationToken = default) {
        if (!_fs.DirectoryExists(_sessionsDirectory)) {
            return Array.Empty<InsightSessionMeta>();
        }

        var files = _fs.EnumerateFiles(_sessionsDirectory, "*.json", SearchOption.TopDirectoryOnly);
        var tasks = files.Select(async file => {
            try {
                return await ExtractSessionMetaAsync(file, cancellationToken).ConfigureAwait(false);
            } catch (OperationCanceledException) { throw; } catch (Exception ex) {
                _logger?.LogWarning(ex, "跳过无法读取的会话文件: {File}", file);
                return null;
            }
        }).ToArray();

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.Where(r => r is not null).Cast<InsightSessionMeta>().ToList();
    }

    /// <summary>
    /// 从单个 JSONL 文件提取 InsightSessionMeta — 对齐 TS logToSessionMeta + extractToolStats
    /// </summary>
    private async Task<InsightSessionMeta?> ExtractSessionMetaAsync(string filePath, CancellationToken cancellationToken) {
        var sessionId = Path.GetFileNameWithoutExtension(filePath);
        if (string.IsNullOrEmpty(sessionId)) return null;

        var entries = await ReadEntriesAsync(_fs, filePath, cancellationToken, _logger).ConfigureAwait(false);
        if (entries.Count == 0) return null;

        var lastWriteTimeUtc = _fs.GetLastWriteTimeUtc(filePath);
        var creationTimeUtc = _fs.GetCreationTimeUtc(filePath);
        var durationMinutes = (lastWriteTimeUtc - creationTimeUtc).TotalMinutes;
        if (durationMinutes < 0) durationMinutes = 0;

        // 统计 — 对齐 TS extractToolStats
        var stats = new SessionStats();

        foreach (var entry in entries) {
            var role = entry.Role;

            // 助手消息统计
            if (string.Equals(role, MessageRoleEnumConstants.Assistant, StringComparison.OrdinalIgnoreCase)) {
                ProcessAssistantEntry(entry, stats.ToolCounts,
                    ref stats.AssistantMessageCount, ref stats.InputTokens, ref stats.OutputTokens, ref stats.LastAssistantTime,
                    ref stats.UsesMcp, ref stats.UsesWebSearch, ref stats.UsesWebFetch, ref stats.UsesTaskAgent);
            }

            // 用户消息统计
            if (string.Equals(role, MessageRoleEnumConstants.User, StringComparison.OrdinalIgnoreCase)) {
                ProcessUserEntry(entry, ref stats.UserMessageCount, ref stats.FirstPrompt, stats.UserMessageTimestamps, ref stats.UserInterruptions);
            }

            // 工具结果中的错误统计
            if (string.Equals(role, MessageRoleEnumConstants.Tool, StringComparison.OrdinalIgnoreCase) ||
                entry.Type == "tool_result") {
                ProcessToolResultEntry(entry, stats.ToolErrorCategories, stats.Languages, stats.ModifiedFiles,
                    ref stats.ToolErrors, ref stats.GitCommits, ref stats.GitPushes, ref stats.LinesAdded, ref stats.LinesRemoved);
            }
        }

        return BuildSessionMeta(new SessionMetaInput(
            new SessionBasics(global::JoinCode.Abstractions.Ids.SessionId.From(sessionId), creationTimeUtc, durationMinutes, stats.UserMessageCount, stats.AssistantMessageCount),
            new SessionUsage(stats.InputTokens, stats.OutputTokens, stats.UserInterruptions, stats.ToolErrors),
            new SessionToolStats(stats.ToolCounts, stats.Languages, stats.ToolErrorCategories),
            new SessionGitStats(stats.GitCommits, stats.GitPushes, stats.LinesAdded, stats.LinesRemoved, stats.ModifiedFiles),
            new SessionFeatureFlags(stats.UsesTaskAgent, stats.UsesMcp, stats.UsesWebSearch, stats.UsesWebFetch),
            stats.FirstPrompt,
            0m,
            stats.UserMessageTimestamps));
    }

    private sealed class SessionStats {
        internal Dictionary<string, int> ToolCounts { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, int> Languages { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, int> ToolErrorCategories { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> ModifiedFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal List<DateTime> UserMessageTimestamps { get; } = [];
        internal DateTime? LastAssistantTime;
        internal int UserMessageCount;
        internal int AssistantMessageCount;
        internal long InputTokens;
        internal long OutputTokens;
        internal int GitCommits;
        internal int GitPushes;
        internal int LinesAdded;
        internal int LinesRemoved;
        internal int UserInterruptions;
        internal int ToolErrors;
        internal bool UsesTaskAgent;
        internal bool UsesMcp;
        internal bool UsesWebSearch;
        internal bool UsesWebFetch;
        internal string? FirstPrompt;
    }

    /// <summary>
    /// 安全累加 Token 数 — 溢出时钳制到 long.MaxValue,避免回绕为负数
    /// </summary>
    /// <param name="current">当前累计值</param>
    /// <param name="addition">本次增量(int 范围,单次不会溢出 long)</param>
    /// <returns>累加结果,溢出时返回 long.MaxValue</returns>
    internal static long SafeAddTokens(long current, int addition) {
        if (addition <= 0) return current;
        if (current > long.MaxValue - addition) return long.MaxValue;
        return current + addition;
    }

    /// <summary>
    /// 安全舍入时长 — NaN/Infinity 返回 0,否则四舍五入到1位小数
    /// </summary>
    /// <param name="durationMinutes">时长(分钟)</param>
    /// <returns>舍入后的时长,异常值返回 0</returns>
    internal static double SafeRoundDuration(double durationMinutes) {
        if (double.IsNaN(durationMinutes) || double.IsInfinity(durationMinutes)) return 0;
        return Math.Round(durationMinutes, 1);
    }

    /// <summary>
    /// 处理助手消息条目 — 统计消息数/Token/工具使用/特殊工具检测 — 纯计算,对齐 TS extractToolStats
    /// </summary>
    internal static void ProcessAssistantEntry(
        TranscriptEntry entry,
        Dictionary<string, int> toolCounts,
        ref int assistantMessageCount,
        ref long inputTokens,
        ref long outputTokens,
        ref DateTime? lastAssistantTime,
        ref bool usesMcp,
        ref bool usesWebSearch,
        ref bool usesWebFetch,
        ref bool usesTaskAgent) {
        assistantMessageCount++;
        inputTokens = SafeAddTokens(inputTokens, entry.PromptTokens);
        outputTokens = SafeAddTokens(outputTokens, entry.CompletionTokens);

        if (entry.Timestamp != default) {
            lastAssistantTime = entry.Timestamp;
        }

        // 工具使用统计
        if (!string.IsNullOrEmpty(entry.ToolName)) {
            var toolName = entry.ToolName;
            toolCounts.TryGetValue(toolName, out var count);
            toolCounts[toolName] = count + 1;

            // 检测特殊工具使用
            usesMcp |= toolName.StartsWith("mcp__", StringComparison.OrdinalIgnoreCase);
            usesWebSearch |= string.Equals(toolName, WebToolNameEnumConstants.WebSearch, StringComparison.OrdinalIgnoreCase);
            usesWebFetch |= string.Equals(toolName, WebToolNameEnumConstants.WebFetch, StringComparison.OrdinalIgnoreCase);
            usesTaskAgent |= string.Equals(toolName, AgentToolNameEnumConstants.Agent, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(toolName, "Task", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// 处理用户消息条目 — 统计人类消息数/首次提示/时间戳/中断检测 — 纯计算
    /// </summary>
    internal static void ProcessUserEntry(
        TranscriptEntry entry,
        ref int userMessageCount,
        ref string? firstPrompt,
        List<DateTime> userMessageTimestamps,
        ref int userInterruptions) {
        // 仅统计有人类文本的消息（非 tool_result）
        var isHumanMessage = !string.IsNullOrWhiteSpace(entry.Content) &&
            entry.Type != "tool_result";

        if (isHumanMessage) {
            userMessageCount++;
            firstPrompt ??= entry.Content.Length > 200 ? entry.Content[..200] : entry.Content;
        }

        if (isHumanMessage && entry.Timestamp != default) {
            userMessageTimestamps.Add(entry.Timestamp);
        }

        // 检测中断
        if (DetectUserInterruption(entry.Content)) {
            userInterruptions++;
        }
    }

    /// <summary>
    /// 检测用户中断标记 — 纯函数,对齐 TS 中断检测
    /// </summary>
    internal static bool DetectUserInterruption(string content) {
        return content.Contains("[Request interrupted by user", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 处理工具结果条目 — 错误统计/分类/语言与文件统计 — 纯计算
    /// </summary>
    internal static void ProcessToolResultEntry(
        TranscriptEntry entry,
        Dictionary<string, int> toolErrorCategories,
        Dictionary<string, int> languages,
        HashSet<string> modifiedFiles,
        ref int toolErrors,
        ref int gitCommits,
        ref int gitPushes,
        ref int linesAdded,
        ref int linesRemoved) {
        if (entry.Content.Contains("is_error\":true", StringComparison.OrdinalIgnoreCase) ||
            entry.Content.Contains("exit code", StringComparison.OrdinalIgnoreCase)) {
            toolErrors++;
            var category = CategorizeToolError(entry.Content);
            toolErrorCategories.TryGetValue(category, out var catCount);
            toolErrorCategories[category] = catCount + 1;
        }

        // 从工具结果中提取语言和文件信息
        ExtractLanguageAndFileStats(entry, languages, modifiedFiles, ref gitCommits, ref gitPushes, ref linesAdded, ref linesRemoved);
    }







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
        var json = await fs.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
        if (json.Length == 0) return [];

        var span = json.AsSpan();
        var entries = new List<TranscriptEntry>(span.Count('\n') + 1);
        var start = 0;
        while (start < span.Length) {
            var nl = span[start..].IndexOf('\n');
            var line = nl < 0 ? span[start..] : span.Slice(start, nl);
            start = nl < 0 ? span.Length : start + nl + 1;
            if (line.Length > 0 && line[^1] == '\r') line = line[..^1];
            if (line.IsWhiteSpace()) continue;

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

    /// <summary>在 '.' 位置按第二个字符分桶匹配扩展名, 每个扩展名每段内容至多计数一次</summary>
    private static void MatchExtensionsAtDot(ReadOnlySpan<char> suffix, ref int seenBits, Dictionary<string, int> languages) {
        if (suffix.Length <= 1) return;
        // ASCII 字母小写折叠后按桶下标直接取候选, 避免每遇到 '.' 做一次字典哈希
        var bucketIdx = (suffix[1] | 0x20) - 'a';
        if ((uint)bucketIdx >= 26) return;
        var candidates = ExtensionsByLetter[bucketIdx];
        for (var i = 0; i < candidates.Length; i++) {
            var candidate = candidates[i];
            var bit = 1 << candidate.Bit;
            if ((seenBits & bit) != 0 || !suffix.StartsWith(candidate.Extension, StringComparison.OrdinalIgnoreCase)) continue;
            seenBits |= bit;
            languages.TryGetValue(candidate.Language, out var langCount);
            languages[candidate.Language] = langCount + 1;
        }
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

        // 从内容中提取文件路径并识别语言: 单次扫描 '.' 位置, 按扩展名第二字符分桶精确匹配,
        // 每个扩展名至多计数一次(与原逐扩展 Contains 语义一致), 不再对每个扩展名全内容扫描
        var span = content.AsSpan();
        var seenBits = 0;
        var pos = 0;
        while (pos < span.Length && seenBits != AllExtensionBits) {
            var found = span[pos..].IndexOf('.');
            if (found < 0) break;
            pos += found;
            MatchExtensionsAtDot(span[pos..], ref seenBits, languages);
            pos++;
        }

        // 检测 Git 操作
        if (content.Contains("git commit", StringComparison.OrdinalIgnoreCase))
            gitCommits++;
        if (content.Contains("git push", StringComparison.OrdinalIgnoreCase))
            gitPushes++;
    }
}