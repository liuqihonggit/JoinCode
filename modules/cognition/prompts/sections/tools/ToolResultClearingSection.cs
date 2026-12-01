namespace Core.Prompts.Sections;

/// <summary>
/// 工具结果清除部分 - 关于工具结果自动清除的说明
/// </summary>
[PromptSection(Name = "tool_result_clearing")]
public static class ToolResultClearingSection {
    /// <summary>
    /// 获取工具结果清除部分的提示词内容
    /// （正文见 resources/prompts/sections/tools/tool_result_clearing.yml）。
    /// </summary>
    /// <returns>工具结果清除说明文本；始终非空。</returns>
    public static string? GetContent() => SectionResources.Content("tool_result_clearing");

    /// <summary>
    /// 创建工具结果清除 Section 实例（内容缓存）。
    /// </summary>
    /// <returns>工具结果清除 Section 实例。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("tool_result_clearing", GetContent);
}
