namespace Core.Prompts.Sections;

/// <summary>
/// 意图识别、目标、愿望拆解与减少留痕短提示（关键词触发注入）。
/// </summary>
[PromptSection(Name = "intent_goal_wish",
    InjectOn = PromptSectionInject.Keyword)]
public static class IntentGoalWishSection {
    /// <summary>
    /// 获取意图·目标·愿望拆解短提示内容（正文见 resources/prompts/sections/rules/intent_goal_wish.yml）。
    /// </summary>
    /// <returns>意图·目标·愿望拆解短提示文本。</returns>
    public static string GetContent() => SectionResources.Content("intent_goal_wish");
}
