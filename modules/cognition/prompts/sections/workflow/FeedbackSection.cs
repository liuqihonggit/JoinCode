namespace Core.Prompts.Sections;

/// <summary>
/// 反馈部分 - 如何向用户提供反馈渠道
/// </summary>
[PromptSection(Name = "feedback")]
public static class FeedbackSection {
    /// <summary>
    /// 获取反馈部分的提示词内容。根据配置拼接反馈渠道与默认指导。
    /// </summary>
    /// <returns>反馈指导文本；若无任何反馈项则返回 null。</returns>
    public static string? GetContent() {
        var issuesExplainer = PromptConfigSnapshot.Current.IssuesExplainer;
        var feedbackChannel = PromptConfigSnapshot.Current.FeedbackChannel;
        var items = new List<string>();

        if (!string.IsNullOrWhiteSpace(issuesExplainer)) {
            items.Add(SectionResources.RenderBlock("feedback", "issues", ("issues_explainer", issuesExplainer)));
        }

        if (!string.IsNullOrWhiteSpace(feedbackChannel)) {
            items.Add(SectionResources.RenderBlock("feedback", "channel", ("feedback_channel", feedbackChannel)));
        }

        // 默认反馈指导
        items.Add(SectionResources.RenderBlock("feedback", "default_guidance",
            ("product_name", BrandConstants.ProductName)));

        if (items.Count == 0) {
            return null;
        }

        var result = new System.Text.StringBuilder();
        result.AppendLine(SectionResources.Block("feedback", "title"));
        result.AppendLine(SectionResources.Block("feedback", "source_note"));
        foreach (var item in items) {
            result.AppendLine($"   - {item}");
        }

        return result.ToString().TrimEnd();
    }

    /// <summary>
    /// 创建反馈 Section 实例（内容缓存）。
    /// </summary>
    /// <returns>反馈 Section 实例。</returns>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("feedback", GetContent);
}