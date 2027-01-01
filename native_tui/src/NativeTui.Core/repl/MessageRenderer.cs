namespace NativeTui.Core.Repl;

/// <summary>
/// 消息渲染器 — 像素级对齐基准消息组件（M5 REPL 主界面）：
/// RenderUser → UserPromptMessage（整行灰底 + ❯ subtle 色 + 正文 text 色 + paddingRight=1）；
/// RenderAssistant → AssistantTextMessage（● text 色 + minWidth 2 + 正文）；
/// RenderToolCall → AssistantToolUseMessage（● + bold 工具名 + 默认样式 (参数摘要)）；
/// RenderToolResult → MessageResponse（"  ⎿  " 前缀整体 dim + 默认正文）。
/// </summary>
public static partial class MessageRenderer
{
    /// <summary>
    /// 渲染用户消息：灰底满行宽（Box stretch），❯ 前缀 subtle 色（无 paddingLeft），
    /// 正文 text 色，paddingRight=1（正文区右边界 = frame.Right - 1）。
    /// TASK418 C-20 — <paramref name="isHovered"/> 为真且开关 <c>Message.UserHoverBackground</c> 开启时，
    /// 整行背景切 <see cref="Theme.UserMessageBackgroundHover"/>（前景/❯/文字列保持不变）。
    /// </summary>
    public static void RenderUser(Screen screen, Rect frame, Theme theme, string text, bool isHovered = false)
    {
        var hoverEnabled = TuiParams.GetInt("Message.UserHoverBackground") != 0;
        var background = theme.UserMessageBackground;
        if (isHovered && hoverEnabled)
        {
            background = theme.UserMessageBackgroundHover;
        }
        var fill = screen.Styles.GetOrAdd(new TextStyle { Background = background });
        for (var col = frame.X; col < frame.Right; col++)
        {
            screen[frame.Y, col] = new Cell(new Rune(' '), fill, CellWidth.Default);
        }

        var pointer = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Subtle, Background = background });
        var body = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Text, Background = background });
        var textRight = frame.Right - 1;
        screen.WriteText(frame.Y, frame.X, $"{Figures.Pointer} ", pointer, textRight);
        // TASK069 B-3 — 换行符渲染为空格分隔（'\n' 宽度 0 被 WriteText 跳过会吞并成 "ab"）；
        // CRLF 折叠单空格。1 行高度语义保持。无换行时复用原串（每帧省 3 次字符串分配）。
        var flattened = text.AsSpan().IndexOfAny('\r', '\n') < 0
            ? text
            : text.Replace("\r\n", "\n").Replace('\n', ' ').Replace('\r', ' ');
        // TASK069 ultrathink 彩虹文字 — 对齐基准 HighlightedThinkingText：命中 /\bultrathink\b/gi
        // 触发词逐字符 7 色循环（utils/thinking.ts getRainbowColor charIndex%7），其余 text 色。
        var position = frame.X + 2;
        var cursor = 0;
        foreach (var (start, end) in UltrathinkHighlighter.FindTriggerPositions(flattened))
        {
            if (start > cursor)
            {
                position = screen.WriteText(frame.Y, position, flattened.AsSpan(cursor, start - cursor), body, textRight);
            }
            for (var i = start; i < end; i++)
            {
                var rainbow = RainbowStyle(screen, theme, UltrathinkHighlighter.RainbowColorIndex(i - start), background);
                position = screen.WriteText(frame.Y, position, flattened[i].ToString(), rainbow, textRight);
            }
            cursor = end;
        }
        if (cursor < flattened.Length)
        {
            screen.WriteText(frame.Y, position, flattened.AsSpan(cursor), body, textRight);
        }
    }

    /// <summary>彩虹色索引 → Theme 的 rainbow 7 色（基准 getRainbowColor 的 C# 映射）。</summary>
    private static int RainbowStyle(Screen screen, Theme theme, int index, Color background)
    {
        var foreground = index switch
        {
            0 => theme.RainbowRed,
            1 => theme.RainbowOrange,
            2 => theme.RainbowYellow,
            3 => theme.RainbowGreen,
            4 => theme.RainbowBlue,
            5 => theme.RainbowIndigo,
            _ => theme.RainbowViolet,
        };
        return screen.Styles.GetOrAdd(new TextStyle { Foreground = foreground, Background = background });
    }

    /// <summary>助手正文起始列（"● " 前缀占 2 个显示列 — 续行同列对齐）。</summary>
    internal const int AssistantContentIndent = 2;

    /// <summary>按显示宽度折行助手正文（\r\n / \r 归一 → 逐行软折）。
    /// Screen.WriteText 以 frame.Right 为界直接丢弃超宽部分（终端软折行在绝对定位网格下不生效），
    /// 不折行会让长句在右缘被截断、句子读不到结尾；测量与渲染必须用同一份折行结果，
    /// 否则高度与实际行数不一致 → 后续消息被压叠。断行策略复用 transcript 详情页（Wrap：
    /// CJK 逐字断、英文单词不腰斩、超长 token 才硬断）。</summary>
    internal static IReadOnlyList<string> WrapAssistantLines(string text, int width)
    {
        var available = Math.Max(1, width - AssistantContentIndent);
        var source = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var lines = new List<string>(source.Length);
        foreach (var line in source)
        {
            lines.AddRange(TranscriptLines.Wrap(line, available));
        }

        return lines.Count > 0 ? lines : [string.Empty];
    }

    /// <summary>渲染助手文本消息：● + 空格（minWidth 2）+ 正文，全部 text 色。
    /// 正文含换行或超宽时逐行渲染（续行与首行正文列对齐）。</summary>
    public static void RenderAssistant(Screen screen, Rect frame, Theme theme, string text) =>
        RenderAssistant(screen, frame, theme, WrapAssistantLines(text, frame.Width));

    /// <summary>渲染已折行的助手正文（测量端算好的行直接消费 — 一帧只折一次）。</summary>
    internal static void RenderAssistant(Screen screen, Rect frame, Theme theme, IReadOnlyList<string> lines)
    {
        var style = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Text });
        screen.WriteText(frame.Y, frame.X, $"{Figures.MessageBullet} ", style, frame.Right);
        for (var i = 0; i < lines.Count && frame.Y + i < screen.Rows; i++)
        {
            screen.WriteText(frame.Y + i, frame.X + AssistantContentIndent, lines[i], style, frame.Right);
        }
    }
}
