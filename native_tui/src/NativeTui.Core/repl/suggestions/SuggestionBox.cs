namespace NativeTui.Core.Repl;

/// <summary>
/// 建议列表渲染 — 对齐基准 PromptInputFooterSuggestions.tsx：
/// 最多 6 条可见（MAX_VISIBLE_ITEMS）；两列布局（"/命令名" + 描述，命令列宽固定防布局跳动）；
/// 选中项 Suggestion 色 / 未选中 dim；滚动窗口以选中项为中心（钳制首尾）。
/// TASK418：类型图标列（Suggest.TypeIcons，命令/文件/参数/shell 窄符号区分）+ 焦点行整行背景条
///（Picker.FocusRowBackground，SelectionBg 铺底、前景保持 Suggestion 色）；开关关闭时逐字节回到旧布局。
/// TASK422：列表内部左右/上下 padding（<see cref="TuiSpacing.SuggestionPaddingX"/> /
/// <see cref="TuiSpacing.SuggestionPaddingY"/>）— 图标/名称/描述/溢出提示整体内缩、上下各留空白行，
/// 焦点行背景条仍铺满 frame 全宽；padding 置 0 时逐字节回到旧布局。
/// </summary>
public sealed class SuggestionBox
{
    /// <summary>可见条数上限（基准非全屏 maxVisibleItems = min(6, rows-3)，TUI 固定 6）。</summary>
    public static readonly int MaxVisibleItems = TuiParams.GetInt("SuggestionBox.MaxVisibleItems"); // yaml默认 6

    /// <summary>类型图标列宽（图标 1 列 + 1 空格；TASK418 — 图标列宽固定防布局跳动）。</summary>
    private static readonly int IconColumnWidth = 2;

    /// <summary>类型图标列开关（TASK418 — Suggest.TypeIcons，默认 1）：1 = 名称前留 2 列类型图标列，0 = 关闭逐字节旧布局。</summary>
    private static bool TypeIconsEnabled => TuiParams.GetInt("Suggest.TypeIcons") == 1;

    /// <summary>焦点行背景条开关（TASK418 — Picker.FocusRowBackground，默认 1）：1 = 焦点行整行 SelectionBg 铺底，0 = 仅焦点前景色。</summary>
    private static bool FocusRowBackgroundEnabled => TuiParams.GetInt("Picker.FocusRowBackground") == 1;

    /// <summary>可见高度 = 上下 padding 行 + min(条数, 上限) + 溢出提示行（超出上限时 1 行）。
    /// TASK422：上下各留 <see cref="TuiSpacing.SuggestionPaddingY"/> 行空白；paddingY 为 0 时逐字节回到旧高度。
    /// 溢出提示是 TASK214 新增：此前 `/` 只画 6 条、无「还有多少 / 怎么翻」，用户以为命令只有 6 个。</summary>
    public int MeasureHeight(int itemCount) =>
        2 * TuiSpacing.SuggestionPaddingY + Math.Min(itemCount, MaxVisibleItems) + (itemCount > MaxVisibleItems ? 1 : 0);

    /// <summary>溢出提示文案 — 告诉用户"还有多少条"和可用按键（TUI 里没有任何可见的按键说明）。</summary>
    internal static string OverflowHint(int itemCount, int visibleCount) =>
        $"还有 {Math.Max(0, itemCount - visibleCount)} 条 · ↑↓ 浏览 · Tab 补全";

    /// <summary>渲染建议列表 — frame 内自顶向下每行一条；选中项 Suggestion 色（焦点行可选整行 SelectionBg 铺底），未选中 dim；
    /// 命令模式命令名带 / 前缀，参数模式裸参数值；描述紧随名称列（超宽截断）；类型图标列开启时图标占 2 列、名称/描述右移；
    /// 超出可见上限时在末行渲染 dim 提示（条数 + 按键）。
    /// TASK422：图标/名称/描述/溢出提示整体内缩 <see cref="TuiSpacing.SuggestionPaddingX"/> 列（右界收至 frame.Right - padX），
    /// 首行下移 <see cref="TuiSpacing.SuggestionPaddingY"/> 行；焦点行背景条仍铺满 frame 全宽；padding 为 0 时逐字节旧布局。</summary>
    public void Render(Screen screen, Rect frame, Theme theme, IReadOnlyList<CommandSuggestion> items, int selectedIndex, int nameColumnWidth, bool argumentMode = false)
    {
        if (items.Count == 0)
        {
            return;
        }

        var padX = TuiSpacing.SuggestionPaddingX;
        var padY = TuiSpacing.SuggestionPaddingY;
        var contentLeft = frame.X + padX;
        var contentRight = frame.Right - padX;
        var topRow = frame.Y + padY;

        var visible = Math.Min(MeasureHeight(items.Count), frame.Height);
        var listRows = Math.Min(visible, Math.Min(items.Count, MaxVisibleItems));
        var startIndex = Math.Clamp(selectedIndex - listRows / 2, 0, items.Count - listRows);
        var selectedStyle = screen.Styles.GetOrAdd(FocusRowStyle(theme));
        var dimStyle = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var prefix = argumentMode ? string.Empty : "/";
        var iconWidth = TypeIconsEnabled ? IconColumnWidth : 0;

        for (var row = 0; row < listRows; row++)
        {
            var index = startIndex + row;
            var item = items[index];
            var style = index == selectedIndex ? selectedStyle : dimStyle;
            var rowY = topRow + row;
            var nameCol = contentLeft + iconWidth;
            var nameBound = Math.Min(nameCol + nameColumnWidth, contentRight);
            if (index == selectedIndex && FocusRowBackgroundEnabled)
            {
                FillRowBackground(screen, frame, rowY, style);
            }

            if (iconWidth > 0)
            {
                screen.WriteText(rowY, contentLeft, IconFor(item, argumentMode), style, contentLeft + 1);
            }

            screen.WriteText(rowY, nameCol, $"{prefix}{item.Name}", style, nameBound);
            if (item.Description.Length > 0)
            {
                screen.WriteText(rowY, nameBound, item.Description, style, contentRight);
            }
        }

        if (items.Count > MaxVisibleItems && visible > listRows)
        {
            screen.WriteText(topRow + listRows, contentLeft, OverflowHint(items.Count, listRows), dimStyle, contentRight);
        }
    }

    /// <summary>焦点行样式 — 背景条开启时前景 Suggestion + 背景 SelectionBg；关闭时仅前景 Suggestion（旧行为零变化）。</summary>
    private static TextStyle FocusRowStyle(Theme theme) => FocusRowBackgroundEnabled
        ? new TextStyle { Foreground = theme.Suggestion, Background = theme.SelectionBg }
        : new TextStyle { Foreground = theme.Suggestion };

    /// <summary>焦点行整行铺底 — frame.X..frame.Right 空白单元填 SelectionBg 背景样式（先铺底后写文字，空白区保留底色）。</summary>
    private static void FillRowBackground(Screen screen, Rect frame, int row, int fillStyle)
    {
        for (var col = frame.X; col < frame.Right; col++)
        {
            screen[row, col] = new Cell(new Rune(' '), fillStyle, CellWidth.Default);
        }
    }

    /// <summary>条目类型 → 1 列宽图标（TASK418 — 几何符号均为窄字符，避免 emoji/宽字符在 conhost 碎字）。
    /// 宿主未注入 Kind 时：参数模式下 Name 含 '/' 判为文件，其余按参数值兜底。</summary>
    private static string IconFor(CommandSuggestion item, bool argumentMode)
    {
        var kind = item.Kind;
        if (kind == SuggestKind.Command && argumentMode)
        {
            kind = item.Name.Contains('/') ? SuggestKind.File : SuggestKind.Argument;
        }

        return kind switch
        {
            SuggestKind.File => "▸",
            SuggestKind.Argument => "·",
            SuggestKind.Shell => "$",
            _ => "⌘",
        };
    }
}
