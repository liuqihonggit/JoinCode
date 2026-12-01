namespace Core.Prompts.Sections;

/// <summary>
/// 工具结果总结部分 - 关于工具结果处理的说明
/// </summary>
[PromptSection(Name = "summarize_tool_results")]
public static class SummarizeToolResultsSection {
    /// <summary>
    /// 创建工具结果总结 Section 实例（内容缓存；
    /// 正文见 resources/prompts/sections/tools/summarize_tool_results.yml）。
    /// </summary>
    /// <returns>工具结果总结 Section 实例。</returns>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("summarize_tool_results",
            () => SectionResources.Content("summarize_tool_results"));
    }
}
