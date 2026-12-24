namespace Core.Prompts.Sections;

/// <summary>
/// 记忆部分 - 关于对话记忆系统
/// </summary>
[PromptSection(Name = "memory", IsDynamic = true)]
public static class MemorySection {
    /// <summary>
    /// 异步获取 memory 部分内容；包含记忆、助手日志与搜索历史。
    /// </summary>
    public static async Task<string?> GetContentAsync() {
        var snapshot = PromptConfigSnapshot.Current;
        var fs = snapshot.FileSystem;
        if (fs is null) return null;

        // 元记忆固定预算模式（总开关 + 注入子开关）：
        // - MetaMemoryTopicLayers 开：只读 .jcc/memory/MEMORY.md 索引并带软/硬预算提示（ADR 0249）；
        // - 关：保持 ADR 0247 的扁平 .jcc/MEMORY.md 全文注入；
        // - MetaMemory 关：保持既有双路径无上限读取行为（便于关闭→开启二值验收与回退）。
        var useMetaMemory = JccFeatureFlags.MetaMemoryEnabled && JccFeatureFlags.MetaMemoryInjectEnabled;
        var metaRender = useMetaMemory
            ? (JccFeatureFlags.MetaMemoryTopicLayersEnabled
                ? await LoadTopicMemoryAsync(fs).ConfigureAwait(false)
                : await LoadMetaMemoryAsync(fs).ConfigureAwait(false))
            : null;
        var memories = metaRender is not null
            ? metaRender.Block
            : await LoadMemoriesAsync(fs).ConfigureAwait(false);
        var memoryContent = string.IsNullOrEmpty(memories) ? "[暂无记忆]" : memories;
        if (JccFeatureFlags.MemoryFreshnessEnabled && !string.IsNullOrEmpty(memories)) {
            var freshnessNote = await BuildFreshnessNoteAsync(fs, metaRender).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(freshnessNote))
                memoryContent = memoryContent.TrimEnd() + "\n" + freshnessNote;
        }

        var sb = new StringBuilder();
        sb.AppendLine(SectionResources.RenderBlock("memory", "header", ("memory_content", memoryContent)));
        await AppendDailyLogAsync(sb, snapshot.DailyLogPromptBuilder).ConfigureAwait(false);
        await AppendSearchHistoryAsync(sb, snapshot.SearchHistoryPromptBuilder).ConfigureAwait(false);
        sb.AppendLine(SectionResources.Block("memory", "when_to_access"));
        AppendRecordingBlock(sb, metaRender);
        sb.AppendLine(SectionResources.Block("memory", "trusting_recall"));
        return sb.ToString();
    }

    /// <summary>
    /// 构建每回合注入的记忆时效提示（ADR 0251）：时间来自 JSON 账本首次登记时间，缺失时回退 mtime。
    /// </summary>
    private static async Task<string> BuildFreshnessNoteAsync(IFileSystem fs, MetaMemoryRender? metaRender) {
        try {
            var cwd = fs.GetCurrentDirectory();
            string? path = null;
            if (metaRender is not null) {
                path = metaRender.LegacyFallback || !metaRender.IsTopic
                    ? MetaMemoryContract.ResolvePath(cwd)
                    : MetaMemoryContract.ResolveIndexPath(cwd);
            } else {
                var candidates = new[] {
                    System.IO.Path.Combine(cwd, "MEMORY.md"),
                    MetaMemoryContract.ResolvePath(cwd)
                };
                path = candidates.FirstOrDefault(p => fs.FileExists(p));
            }
            if (string.IsNullOrEmpty(path) || !fs.FileExists(path) || !MemoryFreshnessNote.IsMemoryFile(path))
                return string.Empty;

            var mtimeMs = new DateTimeOffset(fs.GetLastWriteTimeUtc(path)).ToUnixTimeMilliseconds();
            DateTimeOffset? recordedAt = null;
            if (JccFeatureFlags.MemoryFreshnessJsonLedgerEnabled) {
                var ledger = await MemoryTimestampLedger.ReadAsync(fs, cwd).ConfigureAwait(false);
                recordedAt = MemoryTimestampLedger.FindRecordedAt(ledger, cwd, path);
            }
            return MemoryFreshnessNote.FreshnessNote(mtimeMs, recordedAt).TrimEnd();
        } catch (Exception ex) {
            PromptConfigSnapshot.Current.Logger?.LogWarning("记忆时效提示计算失败: {Error}", ex.Message);
            return string.Empty;
        }
    }

    private static async Task AppendDailyLogAsync(StringBuilder sb, Func<Task<string>>? dailyLogPromptBuilder) {
        if (dailyLogPromptBuilder is null) return;
        try {
            var dailyLogPrompt = await dailyLogPromptBuilder().ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(dailyLogPrompt)) {
                sb.AppendLine();
                sb.AppendLine("<memory_daily_log>");
                sb.AppendLine(dailyLogPrompt.TrimEnd());
                sb.AppendLine("</memory_daily_log>");
            }
        } catch (Exception ex) {
            sb.AppendLine();
            sb.AppendLine($"[助手日志加载失败: {ex.Message}]");
        }
    }

    private static async Task AppendSearchHistoryAsync(StringBuilder sb, Func<string, Task<string>>? searchHistoryPromptBuilder) {
        if (searchHistoryPromptBuilder is null) return;
        try {
            var searchHistoryPrompt = await searchHistoryPromptBuilder(string.Empty).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(searchHistoryPrompt)) {
                sb.AppendLine();
                sb.AppendLine("<memory_search_history>");
                sb.AppendLine(searchHistoryPrompt.TrimEnd());
                sb.AppendLine("</memory_search_history>");
            }
        } catch (Exception ex) {
            sb.AppendLine();
            sb.AppendLine($"[搜索历史加载失败: {ex.Message}]");
        }
    }

    private static void AppendRecordingBlock(StringBuilder sb, MetaMemoryRender? metaRender) {
        if (metaRender is null) {
            sb.AppendLine(SectionResources.Block("memory", "recording"));
            return;
        }
        var maxCharsText = metaRender.MaxChars.ToString(CultureInfo.InvariantCulture);
        var usedCharsText = metaRender.UsedChars.ToString(CultureInfo.InvariantCulture);
        if (metaRender.IsTopic) {
            var softLinesText = MetaMemoryContract.GetSoftMaxLines().ToString(CultureInfo.InvariantCulture);
            var softBytesText = MetaMemoryContract.GetSoftMaxBytes().ToString(CultureInfo.InvariantCulture);
            var topicBlock = JccFeatureFlags.MetaMemoryWriteToolEnabled
                ? SectionResources.RenderBlock("memory", "topic_recording",
                    ("write_tool", MemoryToolNameEnumConstants.MemoryTopicWrite),
                    ("archive_tool", MemoryToolNameEnumConstants.MemoryTopicArchive),
                    ("path", MetaMemoryContract.GetIndexDisplayPath()),
                    ("topic_dir", MetaMemoryContract.GetMemoryDirectoryDisplayPath()),
                    ("max_chars", maxCharsText),
                    ("used_chars", usedCharsText),
                    ("soft_lines", softLinesText),
                    ("soft_bytes", softBytesText))
                : SectionResources.RenderBlock("memory", "topic_recording_readonly",
                    ("path", MetaMemoryContract.GetIndexDisplayPath()),
                    ("topic_dir", MetaMemoryContract.GetMemoryDirectoryDisplayPath()),
                    ("max_chars", maxCharsText),
                    ("used_chars", usedCharsText),
                    ("soft_lines", softLinesText),
                    ("soft_bytes", softBytesText));
            sb.AppendLine(topicBlock);
            return;
        }
        var recordingBlock = JccFeatureFlags.MetaMemoryWriteToolEnabled
            ? SectionResources.RenderBlock("memory", "meta_recording",
                ("write_tool", MemoryToolNameEnumConstants.MemoryMetaWrite),
                ("path", MetaMemoryContract.GetDisplayPath()),
                ("max_chars", maxCharsText),
                ("used_chars", usedCharsText))
            : SectionResources.RenderBlock("memory", "meta_recording_readonly",
                ("path", MetaMemoryContract.GetDisplayPath()),
                ("max_chars", maxCharsText),
                ("used_chars", usedCharsText));
        sb.AppendLine(recordingBlock);
    }

    /// <summary>
    /// 元记忆注入渲染结果 — 供主流程拼接预算提示。
    /// </summary>
    private sealed record MetaMemoryRender(
        string Block,
        int UsedChars,
        int MaxChars,
        bool Truncated,
        bool IsTopic = false,
        int Lines = 0,
        int Bytes = 0,
        bool SoftExceeded = false,
        bool LegacyFallback = false);

    /// <summary>
    /// 加载索引+主题分层模式的项目记忆：只注入 <c>.jcc/memory/MEMORY.md</c> 索引；
    /// 索引缺失但存在旧扁平 <c>.jcc/MEMORY.md</c> 时只读兜底并提示迁移。
    /// </summary>
    private static async Task<MetaMemoryRender> LoadTopicMemoryAsync(IFileSystem fs) {
        var maxChars = MetaMemoryContract.GetMaxChars();
        var maxCharsText = maxChars.ToString(CultureInfo.InvariantCulture);
        var topicDir = MetaMemoryContract.GetMemoryDirectoryDisplayPath();
        var softLines = MetaMemoryContract.GetSoftMaxLines();
        var softBytes = MetaMemoryContract.GetSoftMaxBytes();
        var softLinesText = softLines.ToString(CultureInfo.InvariantCulture);
        var softBytesText = softBytes.ToString(CultureInfo.InvariantCulture);

        MemoryTopicFiles.IndexReadResult read;
        try {
            read = await MemoryTopicFiles.ReadIndexAsync(fs, fs.GetCurrentDirectory()).ConfigureAwait(false);
        } catch (Exception ex) {
            PromptConfigSnapshot.Current.Logger?.LogWarning("项目记忆索引加载失败: {Error}", ex.Message);
            read = new MemoryTopicFiles.IndexReadResult(string.Empty, false, false);
        }

        var displayPath = read.FromLegacyFlat ? MetaMemoryContract.GetDisplayPath() : MetaMemoryContract.GetIndexDisplayPath();
        if (string.IsNullOrWhiteSpace(read.Content)) {
            var emptyBlock = SectionResources.RenderBlock("memory", "topic_empty",
                ("path", MetaMemoryContract.GetIndexDisplayPath()),
                ("topic_dir", topicDir),
                ("max_chars", maxCharsText),
                ("notice", string.Empty));
            return new MetaMemoryRender(emptyBlock, 0, maxChars, false, IsTopic: true);
        }

        var usedChars = MetaMemoryContract.CountChars(read.Content);
        var lines = MetaMemoryContract.CountLines(read.Content);
        var bytes = MetaMemoryContract.CountUtf8Bytes(read.Content);
        var softExceeded = lines > softLines || bytes > softBytes;
        var notice = BuildTopicNotice(read.FromLegacyFlat, lines, bytes, softLines, softBytes, softExceeded);

        var truncated = false;
        var body = read.Content;
        var truncatedNotice = string.Empty;
        if (usedChars > maxChars) {
            body = MetaMemoryContract.TruncateToCharBudget(read.Content, maxChars, out truncated);
            truncatedNotice = "\n" + SectionResources.RenderBlock("memory", "topic_truncated_notice",
                ("used_chars", usedChars.ToString(CultureInfo.InvariantCulture)),
                ("max_chars", maxCharsText));
        }

        var block = SectionResources.RenderBlock("memory", "topic_extracted",
            ("path", displayPath),
            ("topic_dir", topicDir),
            ("used_chars", usedChars.ToString(CultureInfo.InvariantCulture)),
            ("max_chars", maxCharsText),
            ("lines", lines.ToString(CultureInfo.InvariantCulture)),
            ("bytes", bytes.ToString(CultureInfo.InvariantCulture)),
            ("soft_exceeded", softExceeded ? "true" : "false"),
            ("over_budget", truncated ? "true" : "false"),
            ("content", body.TrimEnd()),
            ("notice", notice),
            ("truncated_notice", truncatedNotice));
        return new MetaMemoryRender(block, usedChars, maxChars, truncated, IsTopic: true, lines, bytes, softExceeded, read.FromLegacyFlat);
    }

    private static string BuildTopicNotice(bool legacyFallback, int lines, int bytes, int softLines, int softBytes, bool softExceeded) {
        var notices = new List<string>();
        if (legacyFallback)
            notices.Add(SectionResources.Block("memory", "topic_legacy_notice"));
        if (softExceeded) {
            notices.Add(SectionResources.RenderBlock("memory", "topic_soft_notice",
                ("lines", lines.ToString(CultureInfo.InvariantCulture)),
                ("bytes", bytes.ToString(CultureInfo.InvariantCulture)),
                ("soft_lines", softLines.ToString(CultureInfo.InvariantCulture)),
                ("soft_bytes", softBytes.ToString(CultureInfo.InvariantCulture))));
        }
        return string.Join("\n", notices);
    }

    /// <summary>
    /// 加载固定预算元记忆（规范路径仅一处：<c>{cwd}/{AppDataFolder}/MEMORY.md</c>）；
    /// 文件超限时读取侧按 Unicode 字符截断到预算内并附带超限告警（写侧仍会硬拒绝并引导 AI 精简）。
    /// </summary>
    private static async Task<MetaMemoryRender> LoadMetaMemoryAsync(IFileSystem fs) {
        var maxChars = MetaMemoryContract.GetMaxChars();
        var maxCharsText = maxChars.ToString(CultureInfo.InvariantCulture);
        var displayPath = MetaMemoryContract.GetDisplayPath();
        var path = MetaMemoryContract.ResolvePath(fs.GetCurrentDirectory());

        string? content = null;
        try {
            if (fs.FileExists(path))
                content = await fs.ReadAllTextAsync(path).ConfigureAwait(false);
        } catch (Exception ex) {
            PromptConfigSnapshot.Current.Logger?.LogWarning("元记忆加载失败: {Error}", ex.Message);
        }

        if (string.IsNullOrWhiteSpace(content)) {
            var emptyBlock = SectionResources.RenderBlock("memory", "meta_empty",
                ("path", displayPath), ("max_chars", maxCharsText));
            return new MetaMemoryRender(emptyBlock, 0, maxChars, false);
        }

        var usedChars = MetaMemoryContract.CountChars(content);
        var truncated = false;
        var body = content;
        var truncatedNotice = string.Empty;
        if (usedChars > maxChars) {
            body = MetaMemoryContract.TruncateToCharBudget(content, maxChars, out truncated);
            truncatedNotice = SectionResources.RenderBlock("memory", "meta_truncated_notice",
                ("used_chars", usedChars.ToString(CultureInfo.InvariantCulture)),
                ("max_chars", maxCharsText));
        }

        var block = SectionResources.RenderBlock("memory", "meta_extracted",
            ("path", displayPath),
            ("used_chars", usedChars.ToString(CultureInfo.InvariantCulture)),
            ("max_chars", maxCharsText),
            ("over_budget", truncated ? "true" : "false"),
            ("content", body.TrimEnd()),
            ("truncated_notice", truncatedNotice));
        return new MetaMemoryRender(block, usedChars, maxChars, truncated);
    }

    /// <summary>
    /// 创建 memory 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("memory", GetContentAsync);

    /// <summary>
    /// 从持久化存储加载记忆
    /// </summary>
    private static async Task<string> LoadMemoriesAsync(IFileSystem fs) {
        var memoryPaths = new[]
        {
            Path.Combine(Environment.CurrentDirectory, "MEMORY.md"),
            Path.Combine(Environment.CurrentDirectory, AppDataConstants.AppDataFolder, "MEMORY.md"),
        };

        foreach (var path in memoryPaths) {
            try {
                if (fs.FileExists(path)) {
                    var content = await fs.ReadAllText(path).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(content)) {
                        return SectionResources.RenderBlock("memory", "extracted", ("content", content.Trim()));
                    }
                }
            } catch (Exception ex) {
                PromptConfigSnapshot.Current.Logger?.LogWarning("记忆内容加载失败: {Error}", ex.Message);
            }
        }

        return SectionResources.Block("memory", "placeholder");
    }

    /// <summary>
    /// 创建记忆访问时机部分
    /// </summary>
    public static SystemPromptSection CreateWhenToAccessSection() {
        return SystemPromptSection.Cached("memory_when_to_access",
            () => SectionResources.Block("memory", "when_to_access"));
    }

    /// <summary>
    /// 创建记忆信任指导部分
    /// </summary>
    public static SystemPromptSection CreateTrustingRecallSection() {
        return SystemPromptSection.Cached("memory_trusting_recall",
            () => SectionResources.Block("memory", "trusting_recall"));
    }
}