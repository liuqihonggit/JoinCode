namespace Core.Prompts.Sections;

/// <summary>
/// Skill部分 - 如何使用技能系统
/// </summary>
[PromptSection(Name = "skill")]
public static class SkillSection {
    /// <summary>
    /// 创建 skill 提示词部分（正文见 resources/prompts/sections/domain/skill.yml，工具名由 C# 注入）。
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("skill", () =>
            SectionResources.Render("skill", ("skill_tool", SkillToolNameEnumConstants.Skill)));
    }
}