namespace Core.Prompts.Sections;

/// <summary>
/// 跨项目治理移植短提示（关键词触发注入）：探测→分层→冲突→分批→二值验收。
/// </summary>
[PromptSection(Name = "governance_portability",
    InjectOn = PromptSectionInject.Keyword)]
public static class GovernancePortabilitySection {
    /// <summary>
    /// 获取治理移植短提示内容（正文见 resources/prompts/sections/rules/governance_portability.yml）。
    /// </summary>
    /// <returns>治理移植短提示文本。</returns>
    public static string GetContent() => SectionResources.Content("governance_portability");
}
