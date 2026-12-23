
namespace Core.Prompts.Templates.System;

/// <summary>
/// 提示词建议模板 - 用于生成用户输入建议
/// </summary>
/// <remarks>消费者: PromptSuggestionCallback → IForkSubAgentManager.ForkAsync() → ShouldFilterSuggestion()</remarks>
public static class PromptSuggestionFilter {
    /// <summary>
    /// 建议提示词 — 正文来自 <c>resources/prompts/templates/system/prompt_suggestion.yml</c>。
    /// </summary>
    public static string SuggestionPrompt => PromptResourceLoader.Default.GetContent("prompt_suggestion");

    /// <summary>
    /// 允许的单字建议
    /// </summary>
    public static readonly FrozenSet<string> AllowedSingleWords = FrozenSet.Create(
        // 肯定词
        "yes", "yeah", "yep", "yea", "yup", "sure", "ok", "okay",
        // 动作
        "push", "commit", "deploy", "stop", "continue", "check", "exit", "quit",
        // 否定
        "no"
    );

    private static readonly Regex SilencePatternRegex = new(@"\bsilence is\b|\bstay(s|ing)? silent\b", RegexOptions.IgnoreCase);
    private static readonly Regex SilenceOnlyRegex = new(@"^\W*silence\W*$");
    private static readonly Regex MetaWrapperRegex = new(@"^\(.*\)$|^\[.*\]$");
    private static readonly Regex PrefixLabelRegex = new(@"^\w+:\s");
    private static readonly Regex MultiSentenceRegex = new(@"[.!?]\s+[A-Z]");
    private static readonly Regex EvaluativeRegex = new(@"thanks|thank you|looks good|sounds good|that works|that worked|that's all|nice|great|perfect|makes sense|awesome|excellent", RegexOptions.IgnoreCase);
    private static readonly Regex AssistantVoiceRegex = new(@"^(let me|i'll|i've|i'm|i can|i would|i think|i notice|here's|here is|here are|that's|this is|this will|you can|you should|you could|sure,|of course|certainly)", RegexOptions.IgnoreCase);

    /// <summary>
    /// 检查建议是否应该被过滤
    /// </summary>
    public static bool ShouldFilterSuggestion(string? suggestion) {
        if (string.IsNullOrWhiteSpace(suggestion))
            return true;

        var lower = suggestion.ToLowerInvariant();
        var words = suggestion.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var wordCount = words.Length;

        // 过滤 "done" / 元文本 / 元包装 / 错误消息
        if (IsMetaOrErrorText(suggestion, lower))
            return true;

        // 过滤带前缀标签的
        if (PrefixLabelRegex.IsMatch(suggestion))
            return true;

        // 过滤词数太少的
        if (wordCount < 2) {
            if (suggestion.StartsWith('/'))
                return false; // 允许斜杠命令
            if (!AllowedSingleWords.Contains(lower))
                return true;
        }

        // 过滤词数太多的
        if (wordCount > 12)
            return true;

        // 过滤太长的
        if (suggestion.Length >= WorkflowConstants.ContextCompression.MaxHistorySize)
            return true;

        // 过滤多句子的
        if (MultiSentenceRegex.IsMatch(suggestion))
            return true;

        // 过滤有格式的
        if (suggestion.Contains('\n') || suggestion.Contains("**"))
            return true;

        // 过滤评价性的
        if (EvaluativeRegex.IsMatch(lower))
            return true;

        // 过滤 JoinCode 的声音
        if (AssistantVoiceRegex.IsMatch(suggestion))
            return true;

        return false;
    }

    private static bool IsMetaOrErrorText(string suggestion, string lower) {
        // 过滤 "done"
        if (lower == "done") {
            return true;
        }

        // 过滤元文本
        if (lower == "nothing found" ||
            lower == "nothing found." ||
            lower.StartsWith("nothing to suggest") ||
            lower.StartsWith("no suggestion") ||
            SilencePatternRegex.IsMatch(lower) ||
            SilenceOnlyRegex.IsMatch(lower)) {
            return true;
        }

        // 过滤元包装
        if (MetaWrapperRegex.IsMatch(suggestion)) {
            return true;
        }

        // 过滤错误消息
        return lower.StartsWith("api error:") ||
            lower.StartsWith("prompt is too long") ||
            lower.StartsWith("request timed out") ||
            lower.StartsWith("invalid api key") ||
            lower.StartsWith("image was too large");
    }
}