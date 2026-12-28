namespace JoinCode.Abstractions.Utils;

/// <summary>
/// AI 署名守卫 — 识别并剥离 commit 消息 / PR 文本中的 AI 工具署名（ADR 0258）。
/// <para>
/// 整行移除：<c>Co-Authored-By:</c> 含 AI 供应商（Claude/Anthropic/Doubao/OpenAI/Codex/Copilot/Gemini/Cursor/Aider/Windsurf）、
/// <c>Claude-Session:</c>、独立的 <c>Generated with/ by Claude (Code)</c> 署名行；
/// 行内出现 <c>Generated with Claude Code</c> 尾巴时只剥离该片段并修剪行尾空白。
/// 正规的开发者署名（人类 co-author、普通 Signed-off-by）保持原样。
/// </para>
/// </summary>
public static class CommitAttributionGuard {
    /// <summary>正则在用户输入上的匹配超时（毫秒参数来自 params-guard.yaml）。</summary>
    private static readonly TimeSpan RegexTimeout = FeatureFlagCatalog.GetTimeSpan("CommitAttributionGuard.RegexTimeoutMs");

    private const string GeneratedWithClaude = @"(?:🤖[ \t]*)?generated[ \t]+(?:with|by)[ \t]+\[?claude(?:\s+code)?\]?(?:[ \t]*\([^)\r\n]*\))?";
    private const string StandaloneGeneratedLine = @"^[ \t]*" + GeneratedWithClaude + @"[ \t]*$";

    private static readonly Regex[] WholeLinePatterns = [
        new(@"(?im)^[ \t]*co-authored-by[ \t]*:[^\r\n]*(?:claude|anthropic|doubao|openai|codex|copilot|gemini|cursor|aider|windsurf|noreply@anthropic\.com)[^\r\n]*$",
            RegexOptions.None, RegexTimeout),
        new(@"(?im)^[ \t]*claude-session[ \t]*:[^\r\n]*$", RegexOptions.None, RegexTimeout),
        new(@"(?im)" + StandaloneGeneratedLine, RegexOptions.None, RegexTimeout),
    ];

    private static readonly Regex InlineGeneratedPattern = new(@"(?i)" + GeneratedWithClaude, RegexOptions.None, RegexTimeout);

    /// <summary>文本中是否包含任意 AI 署名标记。</summary>
    /// <param name="text">待检查的 commit 消息或 PR 标题/正文</param>
    /// <returns>命中任一 AI 署名模式时为 true</returns>
    public static bool ContainsAiAttribution(string? text) {
        if (string.IsNullOrEmpty(text)) return false;
        if (InlineGeneratedPattern.IsMatch(text)) return true;
        foreach (var pattern in WholeLinePatterns) {
            if (pattern.IsMatch(text)) return true;
        }
        return false;
    }

    /// <summary>逐行剥离命中 AI 署名的行或片段并修剪末尾空白；无命中时返回原值。</summary>
    /// <param name="text">待处理的 PR 标题或正文</param>
    /// <returns>剥离后的文本；输入为 null 时返回 null</returns>
    public static string? StripAiAttributionLines(string? text) {
        if (string.IsNullOrEmpty(text) || !ContainsAiAttribution(text)) return text;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var kept = new List<string>(lines.Length);
        foreach (var line in lines) {
            if (IsWholeLineAttribution(line)) continue;
            kept.Add(InlineGeneratedPattern.IsMatch(line)
                ? InlineGeneratedPattern.Replace(line, string.Empty).TrimEnd()
                : line);
        }
        return string.Join("\n", kept).TrimEnd();
    }

    /// <summary>构造面向模型/用户的拦截原因（只描述变更，不泄露内部规则编号）。</summary>
    /// <returns>中文拒绝提示</returns>
    public static string BuildDenyReason() =>
        "commit 消息包含 AI 署名标记，已拦截。提交信息只描述本次变更，不要添加任何 AI 署名。\n" +
        "请删除以下形式的行后重试：\n" +
        "- Co-Authored-By: Claude / Doubao / OpenAI 等 AI 署名\n" +
        "- Claude-Session: ...\n" +
        "- Generated with Claude Code / 🤖 Generated with ...";

    private static bool IsWholeLineAttribution(string line) {
        foreach (var pattern in WholeLinePatterns) {
            if (pattern.IsMatch(line)) return true;
        }
        return false;
    }
}