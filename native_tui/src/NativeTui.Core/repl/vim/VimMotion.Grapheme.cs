namespace NativeTui.Core.Repl.Vim;

public static partial class VimMotions {
    /// 同显示列移到相邻视觉行（grapheme 边界对齐，短行钳制行尾）；首/末视觉行外原地不动。
    /// 折行投影复用 InputLineLayout.Wrap + PromptInputBox.LocateVisualCursor（与 InputBuffer 视觉行同一套坐标系）。
    /// </summary>
    /// <param name="text">全文镜像。</param>
    /// <param name="offset">光标偏移。</param>
    /// <param name="dy">视觉行增量（gj=+1 / gk=-1）。</param>
    /// <param name="wrapWidth">折行内容宽（对齐基准 columns 折行语义；&lt;1 归一为 1）。</param>
    public static int MoveVisualLine(string text, int offset, int dy, int wrapWidth)
    {
        var visualLines = InputLineLayout.Wrap(text, Math.Max(1, wrapWidth));
        var (index, displayCol) = PromptInputBox.LocateVisualCursor(text, visualLines, offset);
        var target = index + dy;
        if (target < 0 || target >= visualLines.Count)
        {
            return offset;
        }

        var logicalLines = SplitLines(text);
        var targetVisual = visualLines[target];
        var lineText = logicalLines[Math.Clamp(targetVisual.LogicalLine, 0, logicalLines.Count - 1)];
        var lineStart = LineStartOffset(logicalLines, targetVisual.LogicalLine) + targetVisual.StartOffset;
        return lineStart + OffsetForDisplayCol(lineText, targetVisual, displayCol);
    }

    /// <summary>视觉行内显示列 → char 偏移（逐 grapheme 累计宽度，超行尾钳制 — InputBuffer 同构逻辑）。</summary>
    private static int OffsetForDisplayCol(string lineText, VisualLine visual, int displayCol)
    {
        var pos = visual.StartOffset;
        var width = 0;
        while (pos < visual.StartOffset + visual.Length && width < displayCol)
        {
            if (!GraphemeSegmenter.TryNext(lineText.AsSpan(), pos, out var next))
            {
                break;
            }

            width += RuneWidth.WidthOfGrapheme(lineText.AsSpan(pos, next - pos));
            pos = next;
        }

        return pos - visual.StartOffset;
    }

    // ====================================================================
    // grapheme 边界原语 — 基准 measuredText.nextOffset/prevOffset/snapToGraphemeBoundary
    // ====================================================================

    /// <summary>光标右邻 grapheme 终点（末尾钳制 len — 对齐 InputBuffer.NextGraphemeStart）。</summary>
    public static int NextGraphemeStart(string text, int offset)
    {
        var start = Math.Clamp(offset, 0, text.Length);
        return start < text.Length && GraphemeSegmenter.TryNext(text.AsSpan(), start, out var end)
            ? end
            : text.Length;
    }

    /// <summary>光标左邻 grapheme 起点（0 钳制 — 对齐 InputBuffer.PreviousGraphemeStart）。</summary>
    public static int PrevGraphemeStart(string text, int offset)
    {
        var cursor = Math.Clamp(offset, 0, text.Length);
        var prevStart = 0;
        var start = 0;
        while (start < cursor && GraphemeSegmenter.TryNext(text.AsSpan(), start, out var end))
        {
            if (end >= cursor)
            {
                return start;
            }

            prevStart = start;
            start = end;
        }

        return prevStart;
    }

    /// <summary>
    /// 偏移吸附到不大于自身的最近 grapheme 边界 — 基准 snapToGraphemeBoundary
    ///（Cursor.ts:1516-1529：最大边界 ≤ offset；用于 j/k 列钳制后避免落在 grapheme 中间）。
    /// </summary>
    public static int SnapToGraphemeBoundary(string text, int offset)
    {
        if (offset <= 0)
        {
            return 0;
        }

        if (offset >= text.Length)
        {
            return text.Length;
        }

        var boundary = 0;
        var start = 0;
        while (start <= offset && GraphemeSegmenter.TryNext(text.AsSpan(), start, out var end))
        {
            if (end > offset)
            {
                break;
            }

            boundary = end;
            start = end;
        }

        return boundary;
    }

    /// <summary>取 [offset, 下一 grapheme 边界) 的 grapheme 文本（越界返回空串 — 基准 graphemeAt 语义）。</summary>
    public static string GraphemeAt(string text, int offset)
    {
        if (offset < 0 || offset >= text.Length)
        {
            return string.Empty;
        }

        return GraphemeSegmenter.TryNext(text.AsSpan(), offset, out var end)
            ? text[offset..end]
            : string.Empty;
    }

    /// <summary>末尾 grapheme 长度（空文本返回 1 — 对齐基准 lastGrapheme(...).length || 1，operators.ts:146-148）。</summary>
    public static int LastGraphemeLength(string text)
    {
        if (text.Length == 0)
        {
            return 1;
        }

        var start = 0;
        var lastStart = 0;
        while (start < text.Length && GraphemeSegmenter.TryNext(text.AsSpan(), start, out var end))
        {
            lastStart = start;
            start = end;
        }

        return text.Length - lastStart;
    }

    /// <summary>grapheme 与查找字符相等（长度一致且逐字符相同 — 基准 grapheme === char，多字符 grapheme 不匹配）。</summary>
    private static bool GraphemeEquals(string text, int offset, string ch)
    {
        if (string.IsNullOrEmpty(ch))
        {
            return false;
        }

        if (!GraphemeSegmenter.TryNext(text.AsSpan(), offset, out var end))
        {
            return false;
        }

        if (end - offset != ch.Length)
        {
            return false;
        }

        for (var i = 0; i < ch.Length; i++)
        {
            if (text[offset + i] != ch[i])
            {
                return false;
            }
        }

        return true;
    }

    // ====================================================================
    // 词字符分类 — 基准 Cursor.ts:133-143（VIM_WORD_CHAR_REGEX / WHITESPACE_REGEX）
    // ====================================================================

    /// <summary>
    /// vim 词字符 — 基准 `/^[\p{L}\p{N}\p{M}_]$/u`（Cursor.ts:134）：
    /// 字母/数字/记号/下划线的单字符 grapheme；多字符 grapheme（emoji 链等）不属词字符
    ///（基准正则锚定单字符 — 多 code unit 必不匹配，按标点处理）。
    /// </summary>
    public static bool IsVimWordChar(ReadOnlySpan<char> grapheme)
    {
        return grapheme.Length == 1
            && (char.IsLetter(grapheme[0]) || char.IsNumber(grapheme[0]) || IsMark(grapheme[0]) || grapheme[0] == '_');
    }

    /// <summary>
    /// vim 空白 — 基准 `/\s/` 无锚定 test（Cursor.ts:135,140-141）：grapheme 内任一字符为空白即真
    ///（组合附加符不空白，实际等价首字符；char.IsWhiteSpace 与 JS \s 在 \ufeff/\x85 上有边缘差异，取近似）。
    /// </summary>
    public static bool IsVimWhitespace(ReadOnlySpan<char> grapheme)
    {
        foreach (var c in grapheme)
        {
            if (char.IsWhiteSpace(c))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>vim 标点 — 基准 isVimPunctuation（Cursor.ts:142-143）：非空、非空白、非词字符。</summary>
    public static bool IsVimPunctuation(ReadOnlySpan<char> grapheme) =>
        grapheme.Length > 0 && !IsVimWhitespace(grapheme) && !IsVimWordChar(grapheme);

    /// <summary>光标处单字符是否空白 — 基准 isOverWhitespace（Cursor.ts:986-989：text[offset] 单字符 test；越界 false）。</summary>
    private static bool IsOverWhitespace(string text, int offset) =>
        offset >= 0 && offset < text.Length && char.IsWhiteSpace(text[offset]);

    /// <summary>Unicode Mark 类别（\p{M} = Mn/Mc/Me — 基准词字符正则的记号段）。</summary>
    private static bool IsMark(char c) =>
        char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark;

    /// <summary>
    /// 列钳制定位 — 基准 createCursorWithColumn（Cursor.ts:483-493）：
    /// 列钳制到行内长度后偏移吸附 grapheme 边界（向下吸附 — snapToGraphemeBoundary ≤offset 最大边界）。
    /// </summary>
    private static int ColumnClampedOffset(string text, int lineStart, int lineEnd, int column)
    {
        var lineLength = lineEnd - lineStart;
        var clamped = Math.Min(column, lineLength);
        return SnapToGraphemeBoundary(text, lineStart + clamped);
    }
}
