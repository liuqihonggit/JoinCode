namespace Core.Security.Platform;

/// <summary>
/// 平台护栏基类 — 变更类命令识别、高危命令正则匹配与通用消息构造（共享部分）。
/// </summary>
public abstract partial class PlatformGuardBase {
    private static readonly int MaxMatchedPreviewLength = Math.Max(1, FeatureFlagCatalog.GetInt("PlatformGuardRules.MaxMatchedPreviewLength"));

    /// <summary>判断词列表中是否出现变更类命令（破坏性/写入类）。</summary>
    /// <param name="words">词列表。</param>
    /// <returns>含变更类命令返回 true。</returns>
    protected bool HasMutatingCommand(IReadOnlyList<string> words) {
        foreach (var word in words) {
            var name = NormalizeCommandWord(word);
            if (name.Length > 0 && Rules.MutatingCommands.Contains(name)) return true;
        }
        return false;
    }

    /// <summary>把词归一为命令名（去目录前缀与 .exe/.cmd 后缀，小写；含空白/非命令词返回空）。</summary>
    /// <param name="word">词。</param>
    /// <returns>命令名。</returns>
    protected static string NormalizeCommandWord(string word) {
        var trimmed = word.Trim().Trim('"', '\'');
        if (trimmed.Length == 0 || trimmed.IndexOfAny([' ', '\t', '\r', '\n']) >= 0) return string.Empty;
        var slash = trimmed.LastIndexOfAny(['/', '\\']);
        var name = slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
        foreach (var suffix in new[] { ".exe", ".cmd", ".bat" }) {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) {
                name = name[..^suffix.Length];
                break;
            }
        }
        return name.ToLowerInvariant();
    }

    /// <summary>检查跨平台与平台特有高危命令正则 — 对子命令文本与整条原始命令匹配。</summary>
    private PlatformGuardFinding? CheckDangerousCommands(GuardProbe probe) {
        foreach (var pattern in Rules.CommonDangerousCommandPatterns.Concat(Section.DangerousCommandPatterns)) {
            foreach (var text in EnumerateDangerousCommandTexts(probe)) {
                if (TryMatchPattern(pattern, text, out var matched)) {
                    return CreateDangerousCommandFinding(matched);
                }
            }
        }
        return null;
    }

    private static IEnumerable<string> EnumerateDangerousCommandTexts(GuardProbe probe) {
        foreach (var subcommand in probe.Subcommands) {
            if (!string.IsNullOrWhiteSpace(subcommand)) yield return subcommand;
        }
        if (!string.IsNullOrWhiteSpace(probe.RawText)) yield return probe.RawText;
    }

    /// <summary>正则匹配（带超时；超时按 fail-closed 命中处理）。</summary>
    /// <param name="pattern">正则。</param>
    /// <param name="text">文本。</param>
    /// <param name="matched">命中片段或超时标记。</param>
    /// <returns>命中或超时返回 true。</returns>
    protected static bool TryMatchPattern(Regex pattern, string text, out string matched) {
        matched = string.Empty;
        try {
            var match = pattern.Match(text);
            if (!match.Success) return false;
            matched = match.Value.Length > 0 ? match.Value : pattern.ToString();
            return true;
        } catch (RegexMatchTimeoutException) {
            matched = "(regex timeout)";
            return true;
        }
    }

    /// <summary>批量正则匹配（带超时；超时按 fail-closed 命中处理）。</summary>
    /// <param name="patterns">正则列表。</param>
    /// <param name="text">文本。</param>
    /// <param name="matched">命中片段或超时标记。</param>
    /// <returns>任一命中或超时返回 true。</returns>
    protected static bool TryMatchAny(IReadOnlyList<Regex> patterns, string text, out string matched) {
        foreach (var pattern in patterns) {
            if (TryMatchPattern(pattern, text, out matched)) return true;
        }
        matched = string.Empty;
        return false;
    }

    private PlatformGuardFinding CreateDangerousCommandFinding(string matched)
        => CreateFinding(
            PlatformGuardCategory.DangerousCommand,
            "dangerous-command",
            Preview(matched),
            $"检测到 {DisplayName} 高危命令模式 '{Preview(matched)}' — 该命令命中平台硬拒绝规则，" +
            "执行后会造成不可逆的系统/数据损坏。\n\n" +
            "✅ 推荐做法：停止当前写法，改用只读/局部命令；确需执行请由用户手动操作并先备份。\n" +
            "❌ 禁止尝试：换用等价变体绕过 —— 全部会被拦截。\n" +
            "⚠️ 疑似 MTP 扰动：建议丢弃当前命令，完整重新生成，不要在错误字符串上局部修补。",
            ["停止当前写法并改用只读/局部命令", "确需执行由用户手动操作并先备份"]);

    /// <summary>截断命中片段用于消息展示。</summary>
    /// <param name="text">原文。</param>
    /// <returns>截断后的预览文本。</returns>
    protected static string Preview(string text) {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var singleLine = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length <= MaxMatchedPreviewLength
            ? singleLine
            : singleLine[..MaxMatchedPreviewLength] + "…";
    }
}
