namespace Core.Prompts.Sections;

/// <summary>
/// 获取循环短提示（关键词触发注入）：获取感知尺寸 → 修改动作 → 再获取感知并对比 → 修复 → 循环到收敛。
/// </summary>
[PromptSection(Name = "acquisition_loop",
    InjectOn = PromptSectionInject.Keyword)]
public static class AcquisitionLoopSection {
    /// <summary>
    /// 获取获取循环短提示内容（正文见 resources/prompts/sections/rules/acquisition_loop.yml）。
    /// </summary>
    /// <returns>获取循环短提示文本。</returns>
    public static string GetContent() => SectionResources.Content("acquisition_loop");
}
