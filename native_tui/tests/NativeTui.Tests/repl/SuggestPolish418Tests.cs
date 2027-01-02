namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK418 建议列表美化测试 — 类型图标列（Suggest.TypeIcons）+ 焦点行背景条（Picker.FocusRowBackground）：
/// 图标列开/关二值对照、焦点行整行 SelectionBg 铺底、参数模式类型图标映射、窄 frame 截断不越界、
/// 溢出提示文案与焦点色保持。
/// </summary>
[Collection("suggest-polish-418")]
public sealed class SuggestPolish418Tests
{
    /// <summary>命令建议项构造辅助。</summary>
    private static List<CommandSuggestion> Items(int count, string description = "desc") =>
        Enumerable.Range(0, count).Select(i => new CommandSuggestion($"cmd{i}", description, [], IsHidden: false)).ToList();

    /// <summary>TuiParam 环境变量作用域（用完恢复；与 BannerItemTests 同形态）。
    /// TASK422：作用域内同时把 SuggestionPaddingX/Y 归零，回到旧布局基线，避免 418 列位断言受留白影响。</summary>
    private sealed class ParamScope : IDisposable
    {
        private readonly string? _iconsPrevious;
        private readonly string? _bgPrevious;
        private readonly string? _padXPrevious;
        private readonly string? _padYPrevious;

        /// <summary>创建作用域 — null = 不覆盖该开关（读 yml 默认值）；padding 强制为 0。</summary>
        public ParamScope(int? typeIcons, int? focusBackground)
        {
            _iconsPrevious = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_SUGGEST_TYPEICONS");
            _bgPrevious = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_PICKER_FOCUSROWBACKGROUND");
            _padXPrevious = Environment.GetEnvironmentVariable(TuiParams.EnvNameOf("Spacing.SuggestionPaddingX"));
            _padYPrevious = Environment.GetEnvironmentVariable(TuiParams.EnvNameOf("Spacing.SuggestionPaddingY"));
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SUGGEST_TYPEICONS", typeIcons?.ToString());
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_PICKER_FOCUSROWBACKGROUND", focusBackground?.ToString());
            Environment.SetEnvironmentVariable(TuiParams.EnvNameOf("Spacing.SuggestionPaddingX"), "0");
            Environment.SetEnvironmentVariable(TuiParams.EnvNameOf("Spacing.SuggestionPaddingY"), "0");
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SUGGEST_TYPEICONS", _iconsPrevious);
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_PICKER_FOCUSROWBACKGROUND", _bgPrevious);
            Environment.SetEnvironmentVariable(TuiParams.EnvNameOf("Spacing.SuggestionPaddingX"), _padXPrevious);
            Environment.SetEnvironmentVariable(TuiParams.EnvNameOf("Spacing.SuggestionPaddingY"), _padYPrevious);
        }
    }

    /// <summary>图标列开启（默认）：首列 1 列宽图标 + 1 空格，名称/描述列位整体右移 2 列。</summary>
    [Fact]
    public void Render_TypeIconsOn_IconColumnAndShiftedColumns()
    {
        using var scope = new ParamScope(null, null);
        using var screen = new Screen(cols: 40, rows: 6);
        var box = new SuggestionBox();
        box.Render(screen, new Rect(0, 0, 40, 6), Theme.Dark, Items(3), selectedIndex: 0, nameColumnWidth: 12);

        Assert.Equal("⌘", RowText.Of(screen, 0, 0, 1));
        Assert.Equal(" ", RowText.Of(screen, 0, 1, 1));
        Assert.Equal("/cmd0", RowText.Of(screen, 0, 2, 5));
        Assert.Equal("desc", RowText.Of(screen, 0, 14, 4));
        Assert.Equal("⌘", RowText.Of(screen, 1, 0, 1));
        Assert.Equal("/cmd1", RowText.Of(screen, 1, 2, 5));
    }

    /// <summary>图标列关闭：逐字节回到旧布局 — 名称自 frame.X 起、描述自 nameColumnWidth 起，首列非图标。</summary>
    [Fact]
    public void Render_TypeIconsOff_LegacyLayout()
    {
        using var scope = new ParamScope(typeIcons: 0, focusBackground: null);
        using var screen = new Screen(cols: 40, rows: 6);
        var box = new SuggestionBox();
        box.Render(screen, new Rect(0, 0, 40, 6), Theme.Dark, Items(3), selectedIndex: 0, nameColumnWidth: 12);

        Assert.Equal("/cmd0", RowText.Of(screen, 0, 0, 5));
        Assert.Equal("desc", RowText.Of(screen, 0, 12, 4));
        Assert.NotEqual("⌘", RowText.Of(screen, 0, 0, 1));
    }

    /// <summary>焦点行背景条（默认开）：选中行首尾单元格背景均为 SelectionBg，前景保持 Suggestion；非焦点行无背景。</summary>
    [Fact]
    public void Render_FocusRowBackground_FillsSelectedRowAcrossFrame()
    {
        using var scope = new ParamScope(null, null);
        using var screen = new Screen(cols: 30, rows: 6);
        var box = new SuggestionBox();
        box.Render(screen, new Rect(0, 0, 30, 6), Theme.Dark, Items(3), selectedIndex: 1, nameColumnWidth: 12);

        var selectedStyle = screen.Styles.Get(screen[1, 0].StyleId);
        Assert.Equal(Theme.Dark.SelectionBg, selectedStyle.Background);
        Assert.Equal(Theme.Dark.Suggestion, selectedStyle.Foreground);
        var lastCol = screen.Styles.Get(screen[1, 29].StyleId);
        Assert.Equal(Theme.Dark.SelectionBg, lastCol.Background);
        Assert.Equal("/cmd1", RowText.Of(screen, 1, 2, 5));

        var idleStyle = screen.Styles.Get(screen[0, 0].StyleId);
        Assert.Equal(Color.Default, idleStyle.Background);
    }

    /// <summary>焦点行背景条关闭：选中行仅前景 Suggestion，背景为终端默认色（旧行为零变化）。</summary>
    [Fact]
    public void Render_FocusRowBackgroundOff_NoRowBackground()
    {
        using var scope = new ParamScope(typeIcons: null, focusBackground: 0);
        using var screen = new Screen(cols: 30, rows: 6);
        var box = new SuggestionBox();
        box.Render(screen, new Rect(0, 0, 30, 6), Theme.Dark, Items(3), selectedIndex: 1, nameColumnWidth: 12);

        var selectedStyle = screen.Styles.Get(screen[1, 0].StyleId);
        Assert.Equal(Color.Default, selectedStyle.Background);
        Assert.Equal(Theme.Dark.Suggestion, selectedStyle.Foreground);
    }

    /// <summary>参数模式图标映射：File=▸ / Argument=· / Shell=$；宿主未注入 Kind 时按 Name 是否含 '/' 兜底。</summary>
    [Fact]
    public void Render_ArgumentMode_IconMapping()
    {
        var items = new List<CommandSuggestion>
        {
            new("src/main.cs", "entry", [], IsHidden: false, Kind: SuggestKind.File),
            new("dark", "theme", [], IsHidden: false, Kind: SuggestKind.Argument),
            new("git", "tool", [], IsHidden: false, Kind: SuggestKind.Shell),
            new("src/util.cs", "fallback", [], IsHidden: false),
            new("auto", "fallback", [], IsHidden: false),
        };
        using var scope = new ParamScope(null, null);
        using var screen = new Screen(cols: 40, rows: 6);
        var box = new SuggestionBox();
        box.Render(screen, new Rect(0, 0, 40, 6), Theme.Dark, items, selectedIndex: 0, nameColumnWidth: 16, argumentMode: true);

        Assert.Equal("▸", RowText.Of(screen, 0, 0, 1));
        Assert.Equal("·", RowText.Of(screen, 1, 0, 1));
        Assert.Equal("$", RowText.Of(screen, 2, 0, 1));
        Assert.Equal("▸", RowText.Of(screen, 3, 0, 1));
        Assert.Equal("·", RowText.Of(screen, 4, 0, 1));
        Assert.Equal("src/main.cs", RowText.Of(screen, 0, 2, 11));
    }

    /// <summary>窄 frame：名称/描述截断钳制到 frame.Right，不越界写出。</summary>
    [Fact]
    public void Render_NarrowFrame_ContentWithinRightBound()
    {
        using var scope = new ParamScope(null, null);
        using var screen = new Screen(cols: 10, rows: 3);
        var box = new SuggestionBox();
        box.Render(screen, new Rect(0, 0, 10, 3), Theme.Dark, Items(1), selectedIndex: 0, nameColumnWidth: 12);

        Assert.Equal("/cmd0", RowText.Of(screen, 0, 2, 5));
        // 描述列被 frame.Right 钳制：窄框内描述不写出，名称后空白单元保持空
        Assert.Equal(string.Empty, RowText.Of(screen, 0, 7, 3).TrimEnd());
    }

    /// <summary>溢出提示文案与行数保持：10 条可见 6 行 + 1 行提示，提示文案含剩余条数与按键。</summary>
    [Fact]
    public void Render_OverflowHint_TextAndHeightUnchanged()
    {
        using var scope = new ParamScope(null, null);
        var box = new SuggestionBox();
        Assert.Equal(7, box.MeasureHeight(10));

        using var screen = new Screen(cols: 60, rows: 8);
        box.Render(screen, new Rect(0, 0, 60, 7), Theme.Dark, Items(10), selectedIndex: 0, nameColumnWidth: 12);

        var hint = RowText.Of(screen, 6, 0, 60);
        Assert.Contains("还有 4 条", hint);
        Assert.Contains("↑↓", hint);
        Assert.Contains("Tab", hint);
        Assert.Equal("/cmd0", RowText.Of(screen, 0, 2, 5).TrimEnd());
        Assert.Equal("/cmd5", RowText.Of(screen, 5, 2, 5).TrimEnd());
    }

    /// <summary>既有配色保持：选中行前景 Suggestion，未选中行 dim。</summary>
    [Fact]
    public void Render_SelectedForegroundSuggestion_OthersDim()
    {
        using var scope = new ParamScope(null, null);
        using var screen = new Screen(cols: 40, rows: 6);
        var box = new SuggestionBox();
        box.Render(screen, new Rect(0, 0, 40, 6), Theme.Dark, Items(3), selectedIndex: 1, nameColumnWidth: 12);

        var selected = screen.Styles.Get(screen[1, 0].StyleId);
        Assert.Equal(Theme.Dark.Suggestion, selected.Foreground);
        var idle = screen.Styles.Get(screen[0, 0].StyleId);
        Assert.True(idle.Dim);
    }
}
