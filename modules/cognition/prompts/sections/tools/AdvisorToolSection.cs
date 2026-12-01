namespace Core.Prompts.Sections;

/// <summary>
/// Advisor 工具提示词部分
/// </summary>
[PromptSection(Name = "advisor_tool")]
public static class AdvisorToolSection {
    /// <summary>
    /// Advisor 工具指令（正文见 resources/prompts/sections/tools/advisor_tool.yml）。
    /// </summary>
    public static string AdvisorToolInstructions => SectionResources.Content("advisor_tool");

    /// <summary>
    /// 创建 Advisor 工具提示词部分
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("advisor_tool", () => AdvisorToolInstructions);
    }
}
