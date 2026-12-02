namespace Core.Prompts.Sections;

/// <summary>
/// 归纳整合指导的提示词部分；关键词触发注入。
/// </summary>
[PromptSection(Name = "consolidation",
    InjectOn = PromptSectionInject.Keyword)]
public static class ConsolidationSection {
    /// <summary>
    /// 获取 consolidation 部分内容；归纳整合指导文本（正文见 resources/prompts/sections/memory/consolidation.yml）。
    /// </summary>
    public static string GetContent() => SectionResources.Content("consolidation");

    /// <summary>
    /// 创建 consolidation 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() {
        return SystemPromptSection.Cached("consolidation", GetContent);
    }
}