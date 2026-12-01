namespace Core.Prompts.Sections;

/// <summary>
/// 发现技能部分 - 关于技能发现的指导
/// </summary>
[PromptSection(Name = "discover_skills")]
public static class DiscoverSkillsSection {
    /// <summary>
    /// 创建 discover_skills 提示词部分（正文见 resources/prompts/sections/domain/discover_skills.yml）。
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("discover_skills", () => SectionResources.Content("discover_skills"));
    }
}