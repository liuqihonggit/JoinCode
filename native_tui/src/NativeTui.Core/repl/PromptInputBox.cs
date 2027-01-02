namespace NativeTui.Core.Repl;

/// <summary>
/// 输入框 — 像素级对齐基准 PromptInput.tsx 标志性样式：
/// 上下全宽纯 ─ 分隔线（borderStyle=round 但 borderLeft/Right=false，角字符为空串）
/// + ❯ 提示符（busy 时 dim，基准 PromptChar）
/// + 文本 + 光标（文本 offset 处字符反色，行尾为反色空格块，基准 Cursor.render）。
/// 多行（基准 multiline）：按 \n 拆逻辑行逐行渲染 — 首行带 ❯ 前缀、续行无前缀顶格；
/// 行数超出 frame 高度时贴底滚动窗口（光标行恒可见）；ghost 挂末行尾；光标跨行定位。
/// 单行降级逐字节兼容：无换行符时渲染输出与单行版完全一致（既有测试零破坏）。
/// TASK418：忙态边框流光（P-02）、模式标签/忙态占位（P-05）、整框圆角样式档（P-06）。
/// </summary>
public sealed class PromptInputBox
{
    /// <summary>提示符前缀宽度（❯ + 1 空格，基准 PromptChar 的单一 Text span）。</summary>
    public const int PromptWidth = 2;

    /// <summary>忙态占位提示文案（TASK418 P-05 — 仅 busy 且空输入且 ModeLabel 开关开时出现）。</summary>
    private static readonly string BusyPlaceholderText = "正在生成… · Esc 打断";

    /// <summary>忙态边框流光启用（TASK418 PromptInputBox.BorderShimmer：1 = 忙时在 PromptBorder↔PromptBorderShimmer 间脉冲）。</summary>
    private static bool BorderShimmerEnabled => TuiParams.GetInt("PromptInputBox.BorderShimmer") == 1;

    /// <summary>忙态边框流光往返周期（ms，TASK418 PromptInputBox.BorderShimmerPeriodMs）。</summary>
    private static int BorderShimmerPeriodMs => TuiParams.GetInt("PromptInputBox.BorderShimmerPeriodMs");

    /// <summary>模式标签与忙态占位启用（TASK418 PromptInputBox.ModeLabel：1 = 右上角标签 + 忙态占位；0 = 旧占位行为）。</summary>
    private static bool ModeLabelEnabled => TuiParams.GetInt("PromptInputBox.ModeLabel") == 1;

    /// <summary>圆角样式档左右合计占用列数（round 档各 1 列；plain 档 0）。</summary>
    private static int RoundSideColumns => TuiDisplayFlags.InputBorderStyle == InputBorderStyle.Round ? 2 : 0;

    /// <summary>输入框单侧内部留白列数（TASK422：圆角档边框侧列 1 + Spacing.InputPaddingX；plain 档仅 InputPaddingX）。
    /// PromptCol/TextCol/RightBound 与折行宽统一扣此值；置 0（InputPaddingX=0）且 plain 档时回到旧贴边列位。</summary>
    public static int ContentPaddingX => TuiSpacing.InputPaddingX + (TuiDisplayFlags.InputBorderStyle == InputBorderStyle.Round ? 1 : 0);

    /// <summary>输入框左右合计占用列数（TASK422：2*ContentPaddingX — 折行宽 = cols - PromptWidth - 此值）。</summary>
    private static int SideColumns => 2 * ContentPaddingX;

    /// <summary>
    /// 渲染到指定帧区域：row 0 顶部分隔线，row 1 起提示符 + 文本 + 光标（+ ghost 幽灵后缀），末行底部分隔线。
    /// 软折行（DSG044 L3 — 基准 Cursor.fromText 折行模型）：单逻辑行超宽按 contentCols =
    /// frame.Width - PromptWidth（round 档再减左右各 1 列）折为多视觉行（词边界贪心 + grapheme 宽度），
    /// 视觉行续行顶格；视觉行数超出 frame 高度时贴底滚动窗口（光标行恒可见）。
    /// 首视觉行（视觉行 0 = 逻辑行 0 首视觉行）带 ❯ 前缀，其余视觉行顶格无前缀；
    /// 单行降级逐字节兼容：无折行无换行时渲染输出与单行版完全一致（既有测试零破坏）。
    /// cursorCol 为文本内偏移（0 = 首字符之前），经 LocateVisualCursor 投影到视觉行/列
    ///（光标在折行后段仍可见 — 旧右界截断行为废弃）。
    /// ghostSuffix 非空时以 dim 色渲染在末可见视觉行文本之后。
    /// placeholderOverride 非空时替换默认占位文案（空输入且非 busy 才消费；null = 默认占位零变化）。
    /// TASK418 可选参数（默认值保证 ReplView 与旧测试调用零改动编译）：
    /// permissionMode 为权限模式（null = 未接线，仅 bash 标签可显示）；animTimeMs 为动画时钟（-1 = 取当前时钟，测试传固定值）；
    /// reduceMotion = true 时流光退化为静态边框。
    /// </summary>
    public void Render(Screen screen, Rect frame, Theme theme, string text, int cursorCol, bool busy = false, string ghostSuffix = "", InputMode inputMode = InputMode.Prompt, string? placeholderOverride = null, PermissionMode? permissionMode = null, long animTimeMs = -1, bool reduceMotion = false)
    {
        var bashMode = inputMode == InputMode.Bash;
        var layout = InputLayout.For(frame, TuiDisplayFlags.InputBorderStyle == InputBorderStyle.Round);
        var borderStyle = ResolveBorderStyle(screen, theme, bashMode, busy, reduceMotion, animTimeMs);
        DrawBorder(screen, frame, layout, borderStyle);
        RenderModeLabel(screen, frame, theme, bashMode, permissionMode, layout);

        var promptStyle = busy
            ? screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true }))
            : screen.Styles.GetOrAdd(TuiTypography.Strong(TextStyle.Default));
        var promptChar = bashMode ? "! " : $"{Figures.Pointer} ";
        var visualLines = InputLineLayout.Wrap(text, layout.ContentCols);
        var (cursorVisual, cursorDisplayCol) = LocateVisualCursor(text, visualLines, cursorCol);
        var topLine = FirstVisibleLine(visualLines.Count, Math.Max(1, frame.Height - 2), cursorVisual);
        RenderTextLines(screen, frame, layout, text, visualLines, topLine, promptStyle, promptChar);
        if (text.Length == 0 && string.IsNullOrEmpty(ghostSuffix) && frame.Width > PromptWidth + 4)
        {
            RenderPlaceholder(screen, frame, bashMode, layout, busy, placeholderOverride);
        }
        else
        {
            RenderGhostSuffix(screen, layout, text, visualLines, topLine, ghostSuffix);
        }
        DrawCursor(screen, layout, visualLines, topLine, cursorVisual, cursorDisplayCol);
    }

    /// <summary>输入框总高度（视觉行数 + 2 分隔线）— ReplView 布局按终端宽折行后分配 frame 高度
    ///（DSG044 L3 软折行高度公式；cols = frame 总宽，折行内容宽 = cols - PromptWidth - 圆角档侧列）。</summary>
    public static int HeightForText(string text, int cols) =>
        HeightFor(InputLineLayout.Wrap(text, Math.Max(1, cols - PromptWidth - SideColumns)).Count);

    /// <summary>输入框总高度（顶/底分隔线 + 文本行数）— 接线方按逻辑行数分配 frame 高度。</summary>
    public static int HeightFor(int lineCount) => Math.Max(1, lineCount) + 2;

    /// <summary>边框样式解析：bash 保持既有 Dim 边框；忙态且流光开关开且非 reduced motion 时取脉冲插值色；其余静态 PromptBorder。</summary>
    private static int ResolveBorderStyle(Screen screen, Theme theme, bool bashMode, bool busy, bool reduceMotion, long animTimeMs)
    {
        if (bashMode)
        {
            return screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.PromptBorder, Dim = true });
        }

        if (busy && BorderShimmerEnabled && !reduceMotion)
        {
            return screen.Styles.GetOrAdd(new TextStyle { Foreground = ShimmerColor(theme, animTimeMs) });
        }

        return screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.PromptBorder });
    }

    /// <summary>忙态脉冲色：正弦波在 PromptBorder ↔ PromptBorderShimmer 间往返插值（phase 0..1，pulse 0..1）。</summary>
    private static Color ShimmerColor(Theme theme, long animTimeMs)
    {
        var period = Math.Max(1, BorderShimmerPeriodMs);
        var timeMs = animTimeMs >= 0 ? animTimeMs : Environment.TickCount64;
        var phase = timeMs % period / (double)period;
        var pulse = (Math.Sin(phase * 2 * Math.PI - Math.PI / 2) + 1) / 2;
        return SpinnerMath.Interpolate(theme.PromptBorder, theme.PromptBorderShimmer, pulse);
    }

    /// <summary>边框绘制：plain 档上下规则线（现状）；round 档完整圆角框。</summary>
    private static void DrawBorder(Screen screen, Rect frame, InputLayout layout, int borderStyle)
    {
        if (layout.Round)
        {
            BorderPainter.DrawFull(screen, frame, borderStyle);
            return;
        }

        BorderPainter.DrawRule(screen, frame.Y, frame.X, frame.Width, borderStyle);
        BorderPainter.DrawRule(screen, frame.Y + frame.Height - 1, frame.X, frame.Width, borderStyle);
    }

    /// <summary>顶边框右上角模式标签（TASK418 P-05）：bash 标签用 BashBorder；权限模式标签用 PermissionModeInfo 语义色；Prompt 无标签。
    /// 宽度不足时省略；标签叠写在顶边框规则线之上，不参与文本布局。</summary>
    private static void RenderModeLabel(Screen screen, Rect frame, Theme theme, bool bashMode, PermissionMode? permissionMode, InputLayout layout)
    {
        if (!ModeLabelEnabled)
        {
            return;
        }

        string label;
        Color color;
        if (bashMode)
        {
            label = "bash";
            color = theme.BashBorder;
        }
        else if (permissionMode is { } mode && mode is PermissionMode.Plan or PermissionMode.Bypass or PermissionMode.Unattended)
        {
            label = PermissionModeInfo.ToValue(mode);
            color = PermissionModeInfo.ColorOf(mode, theme);
        }
        else
        {
            return;
        }

        var labelWidth = MeasureDisplayWidth(label);
        if (frame.Width < labelWidth + layout.Pad + 2)
        {
            return;
        }

        var style = screen.Styles.GetOrAdd(TuiTypography.Strong(new TextStyle { Foreground = color }));
        screen.WriteText(frame.Y, layout.RightBound - labelWidth, label, style, layout.RightBound);
    }

    /// <summary>占位文案：闲态保留 Prompt/Bash 两套既有文案（placeholderOverride 非空优先）；忙态且 ModeLabel 开时显示忙态状态短语；忙态且开关关时回到旧行为（不占位）。</summary>
    private static void RenderPlaceholder(Screen screen, Rect frame, bool bashMode, InputLayout layout, bool busy, string? placeholderOverride)
    {
        var dim = screen.Styles.GetOrAdd(TuiTypography.Hint(new TextStyle { Dim = true }));
        if (busy)
        {
            if (ModeLabelEnabled)
            {
                screen.WriteText(frame.Y + 1, layout.TextCol + 1, BusyPlaceholderText, dim, layout.RightBound);
            }

            return;
        }

        var placeholder = placeholderOverride is { Length: > 0 }
            ? placeholderOverride
            : bashMode
                ? "输入 Shell 命令，Enter 执行 · Esc 返回"
                : "输入消息，Enter 发送 · / 命令 · ? 快捷键";
        screen.WriteText(frame.Y + 1, layout.TextCol + 1, placeholder, dim, layout.RightBound);
    }

    /// <summary>按 \n 拆逻辑行（空文本为单空行）。</summary>
    internal static List<string> SplitLogicalLines(string text)
    {
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                lines.Add(text[start..i]);
                start = i + 1;
            }
        }

        lines.Add(text[start..]);
        return lines;
    }

    /// <summary>可见窗口首行 — 贴底优先（显示末尾 maxVisible 行），光标行越窗时滑动窗口保光标可见。</summary>
    internal static int FirstVisibleLine(int lineCount, int maxVisible, int cursorLine)
    {
        var top = Math.Max(0, lineCount - maxVisible);
        top = Math.Min(top, cursorLine);
        top = Math.Max(top, cursorLine - maxVisible + 1);
        return Math.Max(0, top);
    }

    /// <summary>光标所在逻辑行索引（光标前的换行符计数；偏移钳制）。</summary>
    internal static int CursorLineIndex(string text, int cursorCol)
    {
        var clamped = Math.Clamp(cursorCol, 0, text.Length);
        var line = 0;
        for (var i = 0; i < clamped; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    /// <summary>逐视觉行渲染 — 首视觉行（index 0）带 ❯ 前缀，其余视觉行顶格无前缀；可见窗口外的行不画。</summary>
    private static void RenderTextLines(Screen screen, Rect frame, InputLayout layout, string text, List<VisualLine> visualLines, int topLine, int promptStyle, string promptChar)
    {
        var logicalLines = SplitLogicalLines(text);
        var maxVisible = Math.Max(1, frame.Height - 2);
        for (var i = topLine; i < visualLines.Count && i - topLine < maxVisible; i++)
        {
            var row = frame.Y + 1 + (i - topLine);
            var visual = visualLines[i];
            var segment = logicalLines[visual.LogicalLine].Substring(visual.StartOffset, visual.Length);
            if (i == 0)
            {
                screen.WriteText(row, layout.PromptCol, promptChar, promptStyle, layout.RightBound);
                screen.WriteText(row, layout.TextCol, segment, 0, layout.RightBound);
            }
            else
            {
                screen.WriteText(row, layout.ContinuationCol, segment, 0, layout.RightBound);
            }
        }
    }

    /// <summary>ghost 幽灵后缀 — dim 色渲染在末可见视觉行文本之后（单行时与既有行为一致）。</summary>
    private static void RenderGhostSuffix(Screen screen, InputLayout layout, string text, List<VisualLine> visualLines, int topLine, string ghostSuffix)
    {
        if (ghostSuffix.Length == 0)
        {
            return;
        }

        var logicalLines = SplitLogicalLines(text);
        var maxVisible = Math.Max(1, layout.FrameHeight - 2);
        var lastVisible = Math.Min(visualLines.Count - 1, topLine + maxVisible - 1);
        var row = layout.FrameY + 1 + (lastVisible - topLine);
        var visual = visualLines[lastVisible];
        var segment = logicalLines[visual.LogicalLine].Substring(visual.StartOffset, visual.Length);
        var baseCol = lastVisible == 0 ? layout.TextCol : layout.ContinuationCol;
        var dim = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true }));
        screen.WriteText(row, baseCol + MeasureDisplayWidth(segment), ghostSuffix, dim, layout.RightBound);
    }

    /// <summary>在光标屏幕位置写入反色 cell（字符处反色该字符；行尾/空白处为反色空格块）—
    /// 视觉行投影（DSG044 L3）：光标行 = 视觉行索引定位行号，行内列 = 视觉行内显示列
    ///（首视觉行带前缀偏移，其余视觉行顶格；折行后段光标仍可见）。</summary>
    private static void DrawCursor(Screen screen, InputLayout layout, List<VisualLine> visualLines, int topLine, int cursorVisual, int cursorDisplayCol)
    {
        if (cursorVisual < topLine)
        {
            return;
        }

        var inverse = screen.Styles.GetOrAdd(new TextStyle { Inverse = true });
        var row = layout.FrameY + 1 + (cursorVisual - topLine);
        var col = (cursorVisual == 0 ? layout.TextCol : layout.ContinuationCol) + cursorDisplayCol;
        if (col < 0 || col >= layout.RightBound || col >= screen.Cols)
        {
            return;
        }

        screen[row, col] = screen[row, col] with { StyleId = inverse };
    }

    /// <summary>光标视觉行投影（DSG044 L3 — ReplView.InputCursorPos 地基）：cursorCol（char 偏移）
    /// → (视觉行索引, 视觉行内显示列)。视觉行全局 char 区间 = 逻辑行起点 + 视觉行 StartOffset；
    /// 行尾边界归属下一视觉行（软折行断点处行尾 = 下行首同 char 位 — 光标物理在下侧行首，
    /// 末视觉行行尾归属自身）；行内列 = 行首至光标的 grapheme 显示宽度。</summary>
    internal static (int VisualIndex, int DisplayCol) LocateVisualCursor(string text, List<VisualLine> visualLines, int cursorCol)
    {
        var clamped = Math.Clamp(cursorCol, 0, text.Length);
        var logicalLines = SplitLogicalLines(text);
        var logicalStarts = new int[logicalLines.Count + 1];
        for (var i = 0; i < logicalLines.Count; i++)
        {
            logicalStarts[i + 1] = logicalStarts[i] + logicalLines[i].Length + 1;
        }

        var visualIndex = visualLines.Count - 1;
        var globalStart = logicalStarts[visualLines[visualIndex].LogicalLine] + visualLines[visualIndex].StartOffset;
        for (var i = 0; i < visualLines.Count; i++)
        {
            var start = logicalStarts[visualLines[i].LogicalLine] + visualLines[i].StartOffset;
            var end = start + visualLines[i].Length;
            var ownsCursor = clamped < end || (clamped == end && i == visualLines.Count - 1);
            if (clamped >= start && ownsCursor)
            {
                visualIndex = i;
                globalStart = start;
                break;
            }

            if (start > clamped)
            {
                break;
            }
        }

        var lineText = logicalLines[visualLines[visualIndex].LogicalLine];
        var offsetInVisual = clamped - globalStart;
        var segment = lineText.AsSpan(
            visualLines[visualIndex].StartOffset,
            Math.Min(offsetInVisual, visualLines[visualIndex].Length));
        return (visualIndex, MeasureDisplayWidth(segment));
    }

    /// <summary>文本显示宽度（逐 rune 累加 RuneWidth — CJK/emoji 2 列，组合符 0 列）。</summary>
    internal static int MeasureDisplayWidth(ReadOnlySpan<char> text)
    {
        var width = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            width += RuneWidth.Of(rune);
        }

        return width;
    }

    /// <summary>输入框布局列位（plain/round 两档统一由 <see cref="For"/> 计算，plain 档与旧列位逐字节一致）。</summary>
    private readonly record struct InputLayout(int Pad, int PromptCol, int TextCol, int ContinuationCol, int RightBound, int ContentCols, int FrameY, int FrameHeight, bool Round)
    {
        /// <summary>由 frame 与圆角档计算列位：pad 为左/内缩列数（TASK422：圆角档 1 + Spacing.InputPaddingX；plain 档仅 InputPaddingX）。</summary>
        public static InputLayout For(Rect frame, bool round)
        {
            var pad = (round ? 1 : 0) + TuiSpacing.InputPaddingX;
            return new InputLayout(
                pad,
                frame.X + pad,
                frame.X + pad + PromptWidth,
                frame.X + pad,
                frame.Right - pad,
                Math.Max(1, frame.Width - 2 * pad - PromptWidth),
                frame.Y,
                frame.Height,
                round);
        }
    }
}
