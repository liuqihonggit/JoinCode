namespace Core.Prompts.Sections;

/// <summary>
/// 负面情绪关键词检测 Section — 检测用户输入中的负面情绪表达
/// 用 RegexPattern 提供比 Keywords 更复杂的匹配能力（多词短语、变体拼写）
/// </summary>
[PromptSection(Name = "negative")]
public static class NegativeKeywordSection {
    /// <summary>
    /// 获取负面情绪提示词内容 — 引导 AI 以同理心回应用户的不满
    /// </summary>
    public static string GetContent() => SectionResources.Content("negative");
}
