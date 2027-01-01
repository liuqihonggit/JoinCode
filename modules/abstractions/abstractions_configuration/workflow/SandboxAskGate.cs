namespace JoinCode.Abstractions.Configuration;

/// <summary>
/// <c>sandbox.filesystem.ask</c> 命中判定（Claude Code 2.1.354）— 沙箱内命令引用 ask 清单中的路径时，
/// 取消沙箱内自动免确认并转用户确认提示：路径在被提示允许前沙箱内命令不能访问它。
/// <para>按「有边界出现」匹配命令文本：条目前后须是空白、引号、重定向、分隔符等边界（右侧额外的 <c>/</c>、<c>\</c>
/// 表示进入其子路径），避免 <c>secrets</c> 误命中 <c>secrets.bak</c>；<c>~/</c> 同时匹配展开后的 HOME 路径。</para>
/// </summary>
public static class SandboxAskGate {
    /// <summary>
    /// 查找命令文本命中的首个 ask 条目。
    /// </summary>
    /// <param name="input">待检查的命令文本（null/空白返回 null）。</param>
    /// <param name="entries">sandbox.filesystem.ask 路径清单。</param>
    /// <returns>命中的 ask 条目原文；未命中返回 null。</returns>
    public static string? FindMatch(string? input, IReadOnlyList<string>? entries) {
        if (string.IsNullOrWhiteSpace(input) || entries is null || entries.Count == 0) return null;
        for (var i = 0; i < entries.Count; i++) {
            var entry = entries[i]?.Trim();
            if (string.IsNullOrEmpty(entry)) continue;
            if (ContainsEntry(input, entry)) return entries[i];
        }
        return null;
    }

    /// <summary>是否命中 ask 清单（<see cref="FindMatch"/> 的布尔封装）。</summary>
    /// <param name="input">待检查的命令文本。</param>
    /// <param name="entries">sandbox.filesystem.ask 路径清单。</param>
    /// <returns>命中返回 true。</returns>
    public static bool Matches(string? input, IReadOnlyList<string>? entries) => FindMatch(input, entries) is not null;

    private static bool ContainsEntry(string input, string entry) {
        foreach (var candidate in EntryForms(entry)) {
            if (ContainsBounded(input, candidate)) return true;
        }
        return false;
    }

    private static IEnumerable<string> EntryForms(string entry) {
        var trimmed = entry.TrimEnd('/', '\\');
        if (trimmed.Length == 0) trimmed = entry;
        yield return trimmed;
        if (trimmed == "~" || trimmed.StartsWith("~/", StringComparison.Ordinal)) {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(home)) yield break;
            var expanded = trimmed == "~" ? home : home.TrimEnd('/', '\\') + trimmed[1..];
            yield return expanded;
            if (expanded.Contains('\\')) yield return expanded.Replace('\\', '/');
        }
    }

    private static bool ContainsBounded(string text, string needle) {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var start = 0;
        while (start <= text.Length - needle.Length) {
            var index = text.IndexOf(needle, start, comparison);
            if (index < 0) return false;
            if (IsLeftBoundary(text, index) && IsRightBoundary(text, index + needle.Length)) return true;
            start = index + 1;
        }
        return false;
    }

    private static bool IsLeftBoundary(string text, int index) {
        if (index == 0) return true;
        var c = text[index - 1];
        return char.IsWhiteSpace(c) || c is '"' or '\'' or '=' or ':' or '<' or '>' or '(' or '[' or '{' or '|' or ';' or '&' or ',';
    }

    private static bool IsRightBoundary(string text, int index) {
        if (index >= text.Length) return true;
        var c = text[index];
        return char.IsWhiteSpace(c) || c is '/' or '\\' or '"' or '\'' or ')' or ']' or '}' or ';' or '&' or '|' or ',' or ':' or '>' or '<' or '=';
    }
}
