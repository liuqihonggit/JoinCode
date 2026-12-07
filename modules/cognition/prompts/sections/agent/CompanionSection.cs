namespace Core.Prompts.Sections;

/// <summary>
/// Companion (Buddy) 提示词部分
/// </summary>
[PromptSection(Name = "companion")]
public static class CompanionSection {
    /// <summary>
    /// 获取伙伴介绍文本
    /// </summary>
    public static string? GetContent() {
        var name = PromptConfigSnapshot.Current.Companion.Name;
        var species = PromptConfigSnapshot.Current.Companion.Species;
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(species))
            return null;
        return GetCompanionIntroText(name, species);
    }

    /// <summary>
    /// 获取伙伴介绍文本（正文见 resources/prompts/sections/agent/companion.yml）
    /// </summary>
    public static string GetCompanionIntroText(string name, string species) {
        return SectionResources.Render("companion", ("name", name), ("species", species));
    }

    /// <summary>
    /// 创建 companion 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Dynamic("companion", GetContent);
}