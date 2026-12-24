namespace JoinCode.Dream;

/// <summary>
/// 提示词构建器 - 构建记忆整合的4阶段提示词
/// </summary>
public static class ConsolidationPrompt {
    /// <summary>记忆入口文件名</summary>
    public const string EntrypointName = "MEMORY.md";
    /// <summary>入口文件最大行数</summary>
    public static readonly int MaxEntrypointLines = FeatureFlagCatalog.GetInt("ConsolidationPrompt.MaxEntrypointLines"); // yaml默认 200
    /// <summary>目录不存在时的引导提示</summary>
    public const string DirExistsGuidance = "如果目录不存在，请先创建它。";

    /// <summary>
    /// 构建整合提示词
    /// </summary>
    /// <param name="memoryRoot">记忆根目录</param>
    /// <param name="transcriptDir">会话转录目录</param>
    /// <param name="extra">额外上下文（可选）</param>
    /// <returns>构建好的整合提示词字符串</returns>
    public static string BuildPrompt(
        string memoryRoot,
        string transcriptDir,
        string? extra = null) {
        var prompt = PromptResourceLoader.Default.Render("dream_consolidation", new Dictionary<string, string> {
            ["memory_root"] = memoryRoot,
            ["dir_exists_guidance"] = DirExistsGuidance,
            ["transcript_dir"] = transcriptDir,
            ["entrypoint_name"] = EntrypointName,
            ["max_entrypoint_lines"] = MaxEntrypointLines.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });

        if (!string.IsNullOrEmpty(extra)) {
            prompt += PromptResourceLoader.Default.RenderBlock("dream_consolidation", "additional_context", new Dictionary<string, string> {
                ["extra"] = extra,
            });
        }

        return prompt;
    }

    /// <summary>
    /// 构建带有会话列表的额外上下文
    /// </summary>
    /// <param name="sessionIds">会话 ID 集合</param>
    /// <param name="toolConstraints">工具约束说明</param>
    /// <returns>额外上下文字符串</returns>
    public static string BuildExtraContext(IEnumerable<string> sessionIds, string toolConstraints) {
        var sessionList = sessionIds.ToList();
        var sessionsList = sessionList.Count > 0
            ? string.Join("\n", sessionList.Select(id => $"- {id}"))
            : "(none)";

        return $"{toolConstraints}\n\nSessions since last consolidation ({sessionList.Count}):\n{sessionsList}";
    }

    /// <summary>
    /// 构建无工具元记忆整合提示词 — 现有元记忆 + 会话摘录 → 完整替换正文（受 MemoryWiringDreamPersist 开关控制）。
    /// </summary>
    /// <param name="currentMemory">当前元记忆正文。</param>
    /// <param name="maxChars">Unicode 字符预算。</param>
    /// <param name="transcriptExcerpts">会话摘录。</param>
    /// <param name="sessionCount">会话数量。</param>
    /// <returns>系统提示词与用户提示词。</returns>
    public static DreamPrompts BuildMetaMemoryPrompts(
        string currentMemory,
        int maxChars,
        string transcriptExcerpts,
        int sessionCount) {
        var catalog = PromptResourceLoader.Default;
        var current = string.IsNullOrEmpty(currentMemory) ? "（当前为空）" : currentMemory;
        var excerpts = string.IsNullOrEmpty(transcriptExcerpts) ? "（无可用会话摘录）" : transcriptExcerpts;
        var system = catalog.RenderBlock("dream_consolidation", "meta_memory_system", new Dictionary<string, string> {
            ["meta_current_memory"] = current,
            ["meta_current_chars"] = MetaMemoryContract.CountChars(currentMemory).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["meta_max_chars"] = maxChars.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        var user = catalog.RenderBlock("dream_consolidation", "meta_memory_user", new Dictionary<string, string> {
            ["session_count"] = sessionCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["session_excerpts"] = excerpts,
        });
        return new DreamPrompts(system, user);
    }

    /// <summary>
    /// 构建索引+主题分层模式的 Dream 整合提示词（输出保存为 dream-digest 主题并重建索引，ADR 0249）。
    /// </summary>
    /// <param name="currentProjectMemory">当前索引与主题正文摘录。</param>
    /// <param name="maxChars">单主题字符上限。</param>
    /// <param name="transcriptExcerpts">会话摘录。</param>
    /// <param name="sessionCount">会话数量。</param>
    public static DreamPrompts BuildTopicMemoryPrompts(
        string currentProjectMemory,
        int maxChars,
        string transcriptExcerpts,
        int sessionCount) {
        var catalog = PromptResourceLoader.Default;
        var current = string.IsNullOrEmpty(currentProjectMemory) ? "（当前为空）" : currentProjectMemory;
        var excerpts = string.IsNullOrEmpty(transcriptExcerpts) ? "（无可用会话摘录）" : transcriptExcerpts;
        var system = catalog.RenderBlock("dream_consolidation", "meta_topic_system", new Dictionary<string, string> {
            ["meta_current_memory"] = current,
            ["meta_current_chars"] = MetaMemoryContract.CountChars(currentProjectMemory).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["meta_max_chars"] = maxChars.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        var user = catalog.RenderBlock("dream_consolidation", "meta_topic_user", new Dictionary<string, string> {
            ["session_count"] = sessionCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["session_excerpts"] = excerpts,
        });
        return new DreamPrompts(system, user);
    }

    /// <summary>
    /// 工具约束说明 — 正文来自 <c>resources/prompts/templates/dream/dream_consolidation.yml</c>。
    /// </summary>
    public static string ToolConstraints =>
        PromptResourceLoader.Default.GetBlock("dream_consolidation", "tool_constraints");
}