namespace Core.Prompts.Sections;

/// <summary>
/// 开关二值真机验收短提示（关键词触发注入）：多级开关→关→开→对比。
/// </summary>
[PromptSection(Name = "binary_switch_acceptance",
    InjectOn = PromptSectionInject.Keyword)]
public static class BinarySwitchAcceptanceSection {
    /// <summary>
    /// 获取开关二值真机验收短提示内容（正文见 resources/prompts/sections/rules/binary_switch_acceptance.yml）。
    /// </summary>
    /// <returns>开关二值真机验收短提示文本。</returns>
    public static string GetContent() => SectionResources.Content("binary_switch_acceptance");
}
