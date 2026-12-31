namespace McpToolDispatch;

/// <summary>
/// GitHub Run 日志文本处理工具 — 去时间戳、去 ANSI 转义码
/// </summary>
internal static class GitHubRunLogText {
    /// <summary>
    /// 去掉日志行的时间戳前缀和 ANSI 转义码 — "2026-09-07T17:08:27.5016453Z \x1B[36;1mcontent\x1B[0m" → "content"
    /// </summary>
    public static string StripLogTimestamp(string line) {
        var span = line.AsSpan();
        var content = StripTimestampSpan(span);
        if (content.Length == span.Length)
            return StripAnsiEscapes(line);
        return MemoryExtensions.IndexOf(content, '\x1B') < 0 ? content.ToString() : StripAnsiEscapesCore(content);
    }

    /// <summary>
    /// 去时间戳前缀但保留原始切片(零分配)；若含 ANSI 转义码则去转义后的新串写入 ansiBuffer 并返回其 span
    /// </summary>
    internal static ReadOnlySpan<char> StripLogTimestamp(ReadOnlySpan<char> line, ref string? ansiBuffer) {
        var content = StripTimestampSpan(line);
        if (MemoryExtensions.IndexOf(content, '\x1B') < 0)
            return content;
        ansiBuffer = StripAnsiEscapesCore(content);
        return ansiBuffer.AsSpan();
    }

    /// <summary>
    /// 剥离时间戳/entry 前缀 — 返回原行切片零分配；不处理 ANSI 转义码
    /// <para>GitHub Actions 日志格式: "2026-09-07T17:08:27.5016453Z content" → "content"</para>
    /// </summary>
    internal static ReadOnlySpan<char> StripTimestampSpan(ReadOnlySpan<char> span) {
        // 找到第一个 'Z ' 后面的内容
        var zIdx = MemoryExtensions.IndexOf(span, 'Z');
        if (zIdx > 0 && zIdx + 2 < span.Length && span[zIdx + 1] == ' ')
            return span[(zIdx + 2)..];
        // [entry.Name] 前缀的行
        if (span.Length > 0 && span[0] == '[') {
            var closeIdx = MemoryExtensions.IndexOf(span, ']');
            if (closeIdx > 0 && closeIdx + 2 < span.Length)
                return span[(closeIdx + 2)..];
        }
        return span;
    }

    /// <summary>
    /// 去除 ANSI 转义码序列(ESC[...m) — Span 查找 ESC,无 ESC 直接返回零分配
    /// </summary>
    public static string StripAnsiEscapes(string s) {
        return MemoryExtensions.IndexOf(s.AsSpan(), '\x1B') < 0 ? s : StripAnsiEscapesCore(s.AsSpan());
    }

    /// <summary>去除 ANSI 转义码序列(ESC[...m) — 无 ESC 时一次 ToString，有 ESC 走单次构建</summary>
    internal static string StripAnsiEscapes(ReadOnlySpan<char> span) {
        return MemoryExtensions.IndexOf(span, '\x1B') < 0 ? span.ToString() : StripAnsiEscapesCore(span);
    }

    private static string StripAnsiEscapesCore(ReadOnlySpan<char> span) {
        var sb = new StringBuilder(span.Length);
        var i = 0;
        while (i < span.Length) {
            if (span[i] == '\x1B' && i + 1 < span.Length && span[i + 1] == '[') {
                i += 2;
                while (i < span.Length && span[i] != 'm') i++;
                i++;
            } else {
                sb.Append(span[i]);
                i++;
            }
        }
        return sb.ToString();
    }
}