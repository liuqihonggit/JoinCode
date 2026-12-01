namespace JoinCode.Dream;

/// <summary>
/// 提示词构建器 - 构建记忆整合的4阶段提示词
/// </summary>
[PromptTemplate(Name = "dream_consolidation", Category = PromptTemplateCategory.Dream, Description = "记忆整合4阶段提示词", HasParameters = true)]
public static class ConsolidationPrompt {
    /// <summary>记忆入口文件名</summary>
    public const string EntrypointName = "MEMORY.md";
    /// <summary>入口文件最大行数</summary>
    public const int MaxEntrypointLines = 200;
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
    /// 工具约束说明 — 正文来自 <c>resources/prompts/templates/dream/dream_consolidation.yml</c>。
    /// </summary>
    public static string ToolConstraints =>
        PromptResourceLoader.Default.GetBlock("dream_consolidation", "tool_constraints");
}