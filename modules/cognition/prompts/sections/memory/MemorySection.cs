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

        // 元记忆固定预算模式（总开关 + 注入子开关）：只读规范路径 .jcc/MEMORY.md，带预算头与超限截断。
        // 关闭时保持既有双路径无上限读取行为不变（便于关闭→开启二值验收与回退）。
        var useMetaMemory = JccFeatureFlags.MetaMemoryEnabled && JccFeatureFlags.MetaMemoryInjectEnabled;
        var metaRender = useMetaMemory ? await LoadMetaMemoryAsync(fs).ConfigureAwait(false) : null;
        var memories = metaRender is not null
            ? metaRender.Block
            : await LoadMemoriesAsync(fs).ConfigureAwait(false);
        var memoryContent = string.IsNullOrEmpty(memories) ? "[暂无记忆]" : memories;

        var sb = new StringBuilder();
        sb.AppendLine(SectionResources.RenderBlock("memory", "header", ("memory_content", memoryContent)));
        await AppendDailyLogAsync(sb, snapshot.DailyLogPromptBuilder).ConfigureAwait(false);
        await AppendSearchHistoryAsync(sb, snapshot.SearchHistoryPromptBuilder).ConfigureAwait(false);
        sb.AppendLine(SectionResources.Block("memory", "when_to_access"));
        AppendRecordingBlock(sb, metaRender);
        sb.AppendLine(SectionResources.Block("memory", "trusting_recall"));
        return sb.ToString();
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
    private sealed record MetaMemoryRender(string Block, int UsedChars, int MaxChars, bool Truncated);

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