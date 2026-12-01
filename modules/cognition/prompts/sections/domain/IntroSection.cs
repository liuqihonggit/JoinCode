namespace Core.Prompts.Sections;

/// <summary>
/// 介绍部分 - AI助手的身份定义
/// </summary>
[PromptSection(Name = "intro")]
public static class IntroSection {
    /// <summary>
    /// 获取 intro 部分内容；AI 助手身份定义，有自定义介绍时返回自定义内容
    /// （默认正文见 resources/prompts/sections/domain/intro.yml）。
    /// </summary>
    public static string? GetContent() {
        var customIntro = PromptConfigSnapshot.Current.CustomIntro;
        if (!string.IsNullOrWhiteSpace(customIntro)) {
            return customIntro;
        }

        return SectionResources.Content("intro");
    }

    /// <summary>
    /// 创建 intro 提示词部分。
    /// </summary>
    public static SystemPromptSection Create() =>
        SystemPromptSection.Cached("intro", GetContent);
}