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
    /// TASK423 — 开关 <c>Message.UserWrapLines</c>（默认 1）：1 = 显式换行拆段 + 按显示列宽软折，
    /// 续行缩进对齐正文列；0 = 旧单行形态（换行折叠空格、右缘裁剪、1 行高度），行为逐字节回退。
    /// </summary>
    public static void RenderUser(Screen screen, Rect frame, Theme theme, string text, bool isHovered = false)
    {
        var hoverEnabled = TuiParams.GetInt("Message.UserHoverBackground") != 0;
        var background = theme.UserMessageBackground;
        if (isHovered && hoverEnabled)
        {
            background = theme.UserMessageBackgroundHover;
        }

        if (TuiParams.GetInt("Message.UserWrapLines") == 0)
        {
            RenderUserSingleLine(screen, frame, theme, text, background);
            return;
        }

        var fill = screen.Styles.GetOrAdd(new TextStyle { Background = background });
        // TASK426 排版层级：❯ 指针经 Strong 加粗并提为强调色（Suggestion），正文保持主色正常 weight；
        // Typography.Hierarchy=0 或 BoldEmphasis=0 时 helper 原样回退旧 Subtle 前景/非粗体。
        var pointerBase = new TextStyle { Foreground = theme.Subtle, Background = background };
        var pointer = screen.Styles.GetOrAdd(TuiTypography.Strong(
            TuiTypography.HierarchyEnabled ? pointerBase with { Foreground = theme.Suggestion } : pointerBase));
        var body = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Text, Background = background });
        var textRight = frame.Right - 1;
        var lines = WrapUserLines(text, frame.Width);
        for (var rowIndex = 0; rowIndex < lines.Count && frame.Y + rowIndex < screen.Rows; rowIndex++)
        {
            var row = frame.Y + rowIndex;
            for (var col = frame.X; col < frame.Right; col++)
            {
                screen[row, col] = new Cell(new Rune(' '), fill, CellWidth.Default);
            }

            // 首行画 ❯ 前缀；续行两列前缀位留底色，正文与首行正文列对齐。
            if (rowIndex == 0)
            {
                screen.WriteText(row, frame.X, $"{Figures.Pointer} ", pointer, textRight);
            }

            var line = lines[rowIndex];
            var position = frame.X + 2;
            var cursor = 0;
            foreach (var (start, end) in UltrathinkHighlighter.FindTriggerPositions(line))
            {
                if (start > cursor)
                {
                    position = screen.WriteText(row, position, line.AsSpan(cursor, start - cursor), body, textRight);
                }
                for (var i = start; i < end; i++)
                {
                    var rainbow = RainbowStyle(screen, theme, UltrathinkHighlighter.RainbowColorIndex(i - start), background);
                    position = screen.WriteText(row, position, line[i].ToString(), rainbow, textRight);
                }
                cursor = end;
            }
            if (cursor < line.Length)
            {
                screen.WriteText(row, position, line.AsSpan(cursor), body, textRight);
            }
        }
    }

    /// <summary>
    /// 旧单行用户消息形态（开关 <c>Message.UserWrapLines</c>=0 回退路径）：换行折叠为空格、
    /// 右缘裁剪、1 行高度语义。语句与 TASK069 B-3 形态保持一致，不随折行改动。
    /// </summary>
    private static void RenderUserSingleLine(Screen screen, Rect frame, Theme theme, string text, Color background)
    {
        var fill = screen.Styles.GetOrAdd(new TextStyle { Background = background });
        for (var col = frame.X; col < frame.Right; col++)
        {
            screen[frame.Y, col] = new Cell(new Rune(' '), fill, CellWidth.Default);
        }

        var pointerBase = new TextStyle { Foreground = theme.Subtle, Background = background };
        var pointer = screen.Styles.GetOrAdd(TuiTypography.Strong(
            TuiTypography.HierarchyEnabled ? pointerBase with { Foreground = theme.Suggestion } : pointerBase));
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

    /// <summary>按显示宽度折行用户正文（TASK423）：显式 \n / \r\n / \r 先拆段，段内复用
    /// <see cref="TranscriptLines.Wrap"/> 软折（CJK 逐字断、英文单词不腰斩、超长 token 硬断不丢内容）。
    /// 可用列宽 = 帧宽 - 3（"❯ " 前缀占 2 列 + 右侧留白 1 列，与 RenderUser 的 textRight 裁剪列一致；
    /// 续行同列对齐）。测量与渲染必须消费同一份行集，否则高度与实际行数不一致 → 后续消息被压叠或被右缘裁字。</summary>
    internal static IReadOnlyList<string> WrapUserLines(string text, int width)
    {
        var available = Math.Max(1, width - 3);
        var source = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var lines = new List<string>(source.Length);
        foreach (var line in source)
        {
            lines.AddRange(TranscriptLines.Wrap(line, available));
        }

        return lines.Count > 0 ? lines : [string.Empty];
    }

    /// <summary>渲染助手文本消息：● + 空格（minWidth 2）+ 正文；TASK426 层级下圆点 Claude 色 + Strong，正文 text 色。
    /// 正文含换行或超宽时逐行渲染（续行与首行正文列对齐）。</summary>
    public static void RenderAssistant(Screen screen, Rect frame, Theme theme, string text) =>
        RenderAssistant(screen, frame, theme, WrapAssistantLines(text, frame.Width));

    /// <summary>渲染已折行的助手正文（测量端算好的行直接消费 — 一帧只折一次）。</summary>
    internal static void RenderAssistant(Screen screen, Rect frame, Theme theme, IReadOnlyList<string> lines)
    {
        // TASK426 排版层级：● 圆点经 Strong 加粗并提为品牌主色 Claude 与用户指针区分；正文保持主色正常 weight。
        var bodyStyle = new TextStyle { Foreground = theme.Text };
        var bulletBase = new TextStyle { Foreground = theme.Text };
        var bullet = screen.Styles.GetOrAdd(TuiTypography.Strong(
            TuiTypography.HierarchyEnabled ? bulletBase with { Foreground = theme.Claude } : bulletBase));
        var body = screen.Styles.GetOrAdd(bodyStyle);
        screen.WriteText(frame.Y, frame.X, $"{Figures.MessageBullet} ", bullet, frame.Right);
        for (var i = 0; i < lines.Count && frame.Y + i < screen.Rows; i++)
        {
            screen.WriteText(frame.Y + i, frame.X + AssistantContentIndent, lines[i], body, frame.Right);
        }
    }
}
