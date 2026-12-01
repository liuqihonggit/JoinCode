namespace Core.Prompts.Sections;

/// <summary>
/// 输出效率部分 - 如何高效地与用户沟通
/// </summary>
[PromptSection(Name = "output_efficiency")]
public static class OutputEfficiencySection {
    /// <summary>
    /// 创建输出效率提示词部分（正文见 resources/prompts/sections/system/output_efficiency.yml）。
    /// </summary>
    /// <returns>缓存系统提示词部分。</returns>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("output_efficiency", () => SectionResources.Content("output_efficiency"));
    }
}
