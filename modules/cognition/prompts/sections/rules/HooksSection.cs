namespace Core.Prompts.Sections;

/// <summary>
/// Hooks部分 - 关于用户配置的hooks
/// </summary>
[PromptSection(Name = "hooks")]
public static class HooksSection {
    /// <summary>
    /// 创建 hooks 提示词部分（正文见 resources/prompts/sections/rules/hooks.yml）。
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("hooks", () => SectionResources.Content("hooks"));
    }
}