namespace Core.Prompts.Sections;

/// <summary>
/// 替换方法论的提示词部分；关键词触发注入。
/// </summary>
[PromptSection(Name = "replacement_methodology",
    InjectOn = PromptSectionInject.Keyword)]
public static class ReplacementMethodologySection {
    /// <summary>
    /// 获取 replacement_methodology 部分内容；替换方法论文本
    /// （正文见 resources/prompts/sections/rules/replacement_methodology.yml）。
    /// </summary>
    public static string GetContent() => SectionResources.Content("replacement_methodology");

    /// <summary>
    /// 创建 replacement_methodology 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("replacement_methodology", GetContent);
    }
}