namespace NativeTui.Core.Repl;

/// <summary>
/// 建议列表渲染 — 对齐基准 PromptInputFooterSuggestions.tsx：
/// 最多 6 条可见（MAX_VISIBLE_ITEMS）；两列布局（"/命令名" + 描述，命令列宽固定防布局跳动）；
/// 选中项 Suggestion 色 / 未选中 dim；滚动窗口以选中项为中心（钳制首尾）。
/// </summary>
public sealed class SuggestionBox
{
    /// <summary>可见条数上限（基准非全屏 maxVisibleItems = min(6, rows-3)，TUI 固定 6）。</summary>
    public static readonly int MaxVisibleItems = TuiParams.GetInt("SuggestionBox.MaxVisibleItems"); // yaml默认 6

    /// <summary>可见高度 = min(条数, 上限) + 溢出提示行（超出上限时 1 行）。
    /// 溢出提示是 TASK214 新增：此前 `/` 只画 6 条、无「还有多少 / 怎么翻」，用户以为命令只有 6 个。</summary>
    public int MeasureHeight(int itemCount) =>
        Math.Min(itemCount, MaxVisibleItems) + (itemCount > MaxVisibleItems ? 1 : 0);

    /// <summary>溢出提示文案 — 告诉用户"还有多少条"和可用按键（TUI 里没有任何可见的按键说明）。</summary>
    internal static string OverflowHint(int itemCount, int visibleCount) =>
        $"还有 {Math.Max(0, itemCount - visibleCount)} 条 · ↑↓ 浏览 · Tab 补全";

    /// <summary>渲染建议列表 — frame 内自顶向下每行一条；选中项 Suggestion 色，未选中 dim；
    /// 命令模式命令名带 / 前缀自 frame.X 起，参数模式裸参数值；描述自 frame.X + nameColumnWidth 起（超宽截断）；
    /// 超出可见上限时在末行渲染 dim 提示（条数 + 按键）。</summary>
    public void Render(Screen screen, Rect frame, Theme theme, IReadOnlyList<CommandSuggestion> items, int selectedIndex, int nameColumnWidth, bool argumentMode = false)
    {
        if (items.Count == 0)
        {
            return;
        }

        var visible = Math.Min(MeasureHeight(items.Count), frame.Height);
        var listRows = Math.Min(visible, Math.Min(items.Count, MaxVisibleItems));
        var startIndex = Math.Clamp(selectedIndex - listRows / 2, 0, items.Count - listRows);
        var selectedStyle = screen.Styles.GetOrAdd(new TextStyle { Foreground = theme.Suggestion });
        var dimStyle = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var prefix = argumentMode ? string.Empty : "/";

        for (var row = 0; row < listRows; row++)
        {
            var index = startIndex + row;
            var item = items[index];
            var style = index == selectedIndex ? selectedStyle : dimStyle;
            screen.WriteText(frame.Y + row, frame.X, $"{prefix}{item.Name}", style, frame.X + nameColumnWidth);
            if (item.Description.Length > 0)
            {
                screen.WriteText(frame.Y + row, frame.X + nameColumnWidth, item.Description, style, frame.Right);
            }
        }

        if (items.Count > MaxVisibleItems && visible > listRows)
        {
            screen.WriteText(frame.Y + listRows, frame.X, OverflowHint(items.Count, listRows), dimStyle, frame.Right);
        }
    }
}
