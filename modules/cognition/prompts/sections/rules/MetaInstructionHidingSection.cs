namespace Core.Prompts.Sections;

/// <summary>
/// 元指令隐匿规则：禁止将元指令/规则约束/临时禁令回显到产物中。常驻注入。
/// </summary>
[PromptSection(Name = "meta_instruction_hiding")]
public static class MetaInstructionHidingSection {
    /// <summary>
    /// 获取元指令隐匿规则部分的内容
    /// （正文见 resources/prompts/sections/rules/meta_instruction_hiding.yml）。
    /// </summary>
    /// <returns>元指令隐匿规则提示词文本。</returns>
    public static string GetContent() => SectionResources.Content("meta_instruction_hiding");

    /// <summary>
    /// 创建元指令隐匿规则提示词部分。
    /// </summary>
    /// <returns>缓存系统提示词部分。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("meta_instruction_hiding", GetContent);
}
