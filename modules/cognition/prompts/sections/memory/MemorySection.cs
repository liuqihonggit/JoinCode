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
        var fs = PromptConfigSnapshot.Current.FileSystem;
        if (fs is null) return null;

        var dailyLogPromptBuilder = PromptConfigSnapshot.Current.DailyLogPromptBuilder;
        var searchHistoryPromptBuilder = PromptConfigSnapshot.Current.SearchHistoryPromptBuilder;

        var memories = await LoadMemoriesAsync(fs).ConfigureAwait(false);
        var memoryContent = string.IsNullOrEmpty(memories)
            ? "[暂无记忆]"
            : memories;

        var sb = new StringBuilder();
        sb.AppendLine(SectionResources.RenderBlock("memory", "header", ("memory_content", memoryContent)));

        if (dailyLogPromptBuilder is not null) {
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

        if (searchHistoryPromptBuilder is not null) {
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

        sb.AppendLine(SectionResources.Block("memory", "when_to_access"));
        sb.AppendLine(SectionResources.Block("memory", "recording"));
        sb.AppendLine(SectionResources.Block("memory", "trusting_recall"));

        return sb.ToString();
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