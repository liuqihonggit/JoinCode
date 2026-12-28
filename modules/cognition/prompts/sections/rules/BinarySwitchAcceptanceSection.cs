namespace Core.Prompts.Sections;

/// <summary>
/// 开关二值真机验收短提示（关键词触发注入）：AB实验→AB二值开关→真机开验收→真机关验收→提供消融证据不做消融；含多级开关、对比与证据细则；涉及界面→截图验收。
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
