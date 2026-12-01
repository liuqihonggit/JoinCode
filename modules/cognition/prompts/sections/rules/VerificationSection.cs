namespace Core.Prompts.Sections;

/// <summary>
/// 验证部分 - 关于代码验证的要求
/// </summary>
[PromptSection(Name = "verification")]
public static class VerificationSection {
    /// <summary>
    /// 创建 verification 提示词部分（正文见 resources/prompts/sections/rules/verification.yml）。
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("verification", () => SectionResources.Content("verification"));
    }
}