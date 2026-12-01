namespace Core.Prompts.Sections;

/// <summary>
/// 输出样式：学习模式
/// </summary>
[PromptSection(Name = "output_style_learning", Keywords = new[] { "学习", "learning", "边做边学", "教程", "tutorial", "guide" }, InjectOn = PromptSectionInject.Keyword)]
public static class LearningStyleSection {
    /// <summary>
    /// 获取学习模式输出样式部分的内容
    /// （正文见 resources/prompts/sections/system/output_style_learning.yml）。
    /// </summary>
    /// <returns>学习模式样式提示词文本。</returns>
    public static string GetContent() => SectionResources.Content("output_style_learning");

    /// <summary>
    /// 创建学习模式输出样式提示词部分。
    /// </summary>
    /// <returns>缓存系统提示词部分。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("output_style_learning", GetContent);
}