namespace JoinCode.ToolCore.File;

/// <summary>
/// 文件文本纯变换核 — 零 DI、零 IO、零会话、零 Console。
/// <para>宿主 <c>FileEditLogic</c>（带写防御/审计/诊断）与分组 exe <c>jcc-tool-file</c>（纯 BCL 薄壳）
/// 共用本类，两侧只保留各自的策略与防御，不再各写一份行编辑算法。</para>
/// </summary>
public static class FileTextCore {
    /// <summary>
    /// 按 CRLF / LF / CR 切行，末尾换行不产生空行 —— 与 <c>File.ReadAllLines</c> 口径一致。
    /// </summary>
    public static string[] SplitLines(string text) {
        if (text.Length == 0) return [];
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++) {
            if (text[i] is not ('\r' or '\n')) continue;
            lines.Add(text[start..i]);
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            start = i + 1;
        }
        if (start < text.Length) lines.Add(text[start..]);
        return [.. lines];
    }

    /// <summary>仅替换第一处匹配；未找到时原样返回。</summary>
    public static string ReplaceFirst(string text, string oldValue, string newValue) {
        var index = text.IndexOf(oldValue, StringComparison.Ordinal);
        return index < 0 ? text : text[..index] + newValue + text[(index + oldValue.Length)..];
    }

    /// <summary>按 <paramref name="replaceAll"/> 选择全量或首处字符串替换。</summary>
    public static string Replace(string text, string oldValue, string newValue, bool replaceAll) =>
        replaceAll
            ? text.Replace(oldValue, newValue, StringComparison.Ordinal)
            : ReplaceFirst(text, oldValue, newValue);

    /// <summary>统计 <paramref name="substring"/> 在 <paramref name="text"/> 中的非重叠出现次数。</summary>
    public static int CountOccurrences(string text, string substring) {
        if (string.IsNullOrEmpty(substring) || string.IsNullOrEmpty(text))
            return 0;

        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(substring, index, StringComparison.Ordinal)) != -1) {
            count++;
            index += substring.Length;
        }
        return count;
    }

    /// <summary>按正则替换；<paramref name="replaceAll"/> 为 false 时只替换首个匹配。</summary>
    public static string RegexReplace(string text, string pattern, string replacement, bool replaceAll, System.Text.RegularExpressions.RegexOptions options = System.Text.RegularExpressions.RegexOptions.None) {
        var regex = new System.Text.RegularExpressions.Regex(pattern, options);
        return replaceAll ? regex.Replace(text, replacement) : regex.Replace(text, replacement, 1);
    }

    /// <summary>
    /// 在指定下标插入新行（下标由调用方按各自 0-based / after-line 语义换算）。
    /// </summary>
    public static List<string> InsertLinesAt(IReadOnlyList<string> lines, int index, string newContent) {
        var result = new List<string>(lines.Count + 1);
        for (var i = 0; i < lines.Count; i++) {
            if (i == index) result.AddRange(newContent.Split('\n'));
            result.Add(lines[i]);
        }
        if (index >= lines.Count) result.AddRange(newContent.Split('\n'));
        return result;
    }

    /// <summary>
    /// 删除 1-based 闭区间 <c>[startLine, endLine]</c> 内的行；<c>endLine</c> 超出总行数时自动截断。
    /// </summary>
    public static List<string> DeleteLines(IReadOnlyList<string> lines, int startLine, int endLine) {
        var actualEnd = Math.Min(endLine, lines.Count);
        var result = new List<string>(lines.Count);
        for (var i = 0; i < lines.Count; i++) {
            var lineNumber = i + 1;
            if (lineNumber < startLine || lineNumber > actualEnd)
                result.Add(lines[i]);
        }
        return result;
    }
}
