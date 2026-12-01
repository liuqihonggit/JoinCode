namespace Core.Prompts.Sections;

/// <summary>
/// 输出样式：解释性模式
/// </summary>
[PromptSection(Name = "output_style_explanatory", Keywords = new[] { "解释", "explanatory", "教学", "educational", "说明", "详解", "讲解", "explain", "tutorial", "大白话", "Q&A", "ASD-STE100" }, InjectOn = PromptSectionInject.Keyword)]
public static class ExplanatoryStyleSection {
    /// <summary>
    /// 获取解释性输出样式部分的内容
    /// （正文见 resources/prompts/sections/system/output_style_explanatory.yml）。
    /// </summary>
    /// <returns>解释性样式提示词文本。</returns>
    public static string GetContent() => SectionResources.Content("output_style_explanatory");

    /// <summary>
    /// 创建解释性输出样式提示词部分。
    /// </summary>
    /// <returns>缓存系统提示词部分。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("output_style_explanatory", GetContent);
}