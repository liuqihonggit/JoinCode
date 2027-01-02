namespace NativeTui.Tests.Repl.Suggestions;

/// <summary>
/// TASK422 补全列表留白测试 — <see cref="TuiSpacing.SuggestionPaddingX"/> / <see cref="TuiSpacing.SuggestionPaddingY"/>：
/// 图标/名称/描述/溢出提示整体内缩、上下各留空白行；焦点行背景条仍铺满 frame 全宽；
/// padding 置 0 时逐字节回到旧布局。环境变量经 try/finally 还原，避免测试间污染。
/// </summary>
[Collection("suggest-polish-418")]
public sealed class SuggestionSpacing422Tests
{
    /// <summary>建议项构造辅助。</summary>
    private static List<CommandSuggestion> Items(int count, string description = "desc") =>
        Enumerable.Range(0, count).Select(i => new CommandSuggestion($"cmd{i}", description, [], IsHidden: false)).ToList();

    /// <summary>在指定 padding 取值下执行动作（try/finally 还原两个 Spacing 环境变量）。</summary>
    private static void WithSpacing(int padX, int padY, Action action)
    {
        var xEnv = TuiParams.EnvNameOf("Spacing.SuggestionPaddingX");
        var yEnv = TuiParams.EnvNameOf("Spacing.SuggestionPaddingY");
        var previousX = Environment.GetEnvironmentVariable(xEnv);
        var previousY = Environment.GetEnvironmentVariable(yEnv);
        Environment.SetEnvironmentVariable(xEnv, padX.ToString());
        Environment.SetEnvironmentVariable(yEnv, padY.ToString());
        try
        {
            action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(xEnv, previousX);
            Environment.SetEnvironmentVariable(yEnv, previousY);
        }
    }

    /// <summary>paddingY=1：可见高度上下各加 1 行（min(条数,6) + 2；溢出场景再加 1 行提示）。</summary>
    [Fact]
    public void MeasureHeight_WithPaddingOne_AddsTopAndBottomRows()
    {
        WithSpacing(1, 1, () =>
        {
            var box = new SuggestionBox();
            Assert.Equal(5, box.MeasureHeight(3));
            Assert.Equal(8, box.MeasureHeight(6));
            Assert.Equal(9, box.MeasureHeight(10));
        });
    }

    /// <summary>paddingY=0：高度逐字节回到旧公式（min(条数,6) + 溢出提示行）。</summary>
    [Fact]
    public void MeasureHeight_WithPaddingZero_FallsBackToLegacyHeight()
    {
        WithSpacing(0, 0, () =>
        {
            var box = new SuggestionBox();
            Assert.Equal(3, box.MeasureHeight(3));
            Assert.Equal(6, box.MeasureHeight(6));
            Assert.Equal(7, box.MeasureHeight(10));
        });
    }

    /// <summary>padding=1：图标/名称/描述整体右移 1 列、首行下移 1 行，上下左右各留 1 列/行空白。</summary>
    [Fact]
    public void Render_PaddingOne_ContentShiftedInwardAndDown()
    {
        WithSpacing(1, 1, () =>
        {
            using var screen = new Screen(cols: 40, rows: 5);
            var box = new SuggestionBox();
            box.Render(screen, new Rect(0, 0, 40, 5), Theme.Dark, Items(3), selectedIndex: 0, nameColumnWidth: 12);

            // 上方/下方 padding 行保持空白
            Assert.Equal(Cell.Blank, screen[0, 0]);
            Assert.Equal(Cell.Blank, screen[4, 0]);
            // 焦点行（selectedIndex=0 → row 1）背景条铺满 frame 全宽：左缘格为空格、背景 SelectionBg（不内缩）
            Assert.Equal(new Rune(' '), screen[1, 0].Value);
            var focusBg = screen.Styles.Get(screen[1, 0].StyleId);
            Assert.Equal(Theme.Dark.SelectionBg, focusBg.Background);
            // 图标列自 col 1 起，名称自 col 3 起（图标列宽 2），描述自 col 15 起
            Assert.Equal("⌘", RowText.Of(screen, 1, 1, 1));
            Assert.Equal(" ", RowText.Of(screen, 1, 2, 1));
            Assert.Equal("/cmd0", RowText.Of(screen, 1, 3, 5));
            Assert.Equal("desc", RowText.Of(screen, 1, 15, 4));
            Assert.Equal("/cmd1", RowText.Of(screen, 2, 3, 5));
        });
    }

    /// <summary>paddingX=1：描述右界收至 frame.Right - 1，最右缘一列不写内容（不贴边）。</summary>
    [Fact]
    public void Render_PaddingOne_RightBoundInset_DescriptionDoesNotTouchEdge()
    {
        WithSpacing(1, 1, () =>
        {
            using var screen = new Screen(cols: 20, rows: 3);
            var box = new SuggestionBox();
            var items = new List<CommandSuggestion> { new("cmd0", "0123456789abcdefghij", [], IsHidden: false) };
            box.Render(screen, new Rect(0, 0, 20, 3), Theme.Dark, items, selectedIndex: 0, nameColumnWidth: 12);

            // 名称 col 3、描述 col 15 起；右界 19，col 19 留空
            Assert.Equal("/cmd0", RowText.Of(screen, 1, 3, 5).TrimEnd());
            Assert.Equal("0123", RowText.Of(screen, 1, 15, 4));
            Assert.Equal(string.Empty, RowText.Of(screen, 1, 19, 1).TrimEnd());
        });
    }

    /// <summary>padding 内缩不影响焦点行背景条：SelectionBg 仍铺满 frame.X..frame.Right 全宽。</summary>
    [Fact]
    public void Render_FocusRowBackground_StillFillsFullFrameDespitePadding()
    {
        WithSpacing(1, 1, () =>
        {
            using var screen = new Screen(cols: 30, rows: 5);
            var box = new SuggestionBox();
            box.Render(screen, new Rect(0, 0, 30, 5), Theme.Dark, Items(3), selectedIndex: 1, nameColumnWidth: 12);

            // 焦点行 = 首行 paddingY + 1 = 第 2 行；首尾单元格背景均为 SelectionBg（全宽铺底，不内缩）
            var first = screen.Styles.Get(screen[2, 0].StyleId);
            Assert.Equal(Theme.Dark.SelectionBg, first.Background);
            var last = screen.Styles.Get(screen[2, 29].StyleId);
            Assert.Equal(Theme.Dark.SelectionBg, last.Background);
            Assert.Equal("/cmd1", RowText.Of(screen, 2, 3, 5));
        });
    }

    /// <summary>溢出提示随行 paddingY 下移、随 paddingX 内缩；提示行之后仍留底部 padding 行。</summary>
    [Fact]
    public void Render_OverflowHint_ShiftedByPaddingXAndY()
    {
        WithSpacing(1, 1, () =>
        {
            using var screen = new Screen(cols: 60, rows: 9);
            var box = new SuggestionBox();
            box.Render(screen, new Rect(0, 0, 60, 9), Theme.Dark, Items(10), selectedIndex: 0, nameColumnWidth: 12);

            Assert.Equal(Cell.Blank, screen[0, 0]);
            Assert.Equal("/cmd0", RowText.Of(screen, 1, 3, 5).TrimEnd());
            Assert.Equal("/cmd5", RowText.Of(screen, 6, 3, 5).TrimEnd());
            // 提示行 = 1 + 6 = 第 7 行，col 1 起
            var hint = RowText.Of(screen, 7, 1, 59);
            Assert.Contains("还有 4 条", hint);
            Assert.Contains("↑↓", hint);
            Assert.Contains("Tab", hint);
            Assert.Equal(Cell.Blank, screen[8, 0]);
        });
    }

    /// <summary>padding=0：逐字节旧布局 — 图标 col 0、名称 col 2、描述 col 14、首行 row 0。</summary>
    [Fact]
    public void Render_PaddingZero_FallsBackToLegacyLayout()
    {
        WithSpacing(0, 0, () =>
        {
            var box = new SuggestionBox();
            Assert.Equal(7, box.MeasureHeight(10));

            using var screen = new Screen(cols: 40, rows: 6);
            box.Render(screen, new Rect(0, 0, 40, 6), Theme.Dark, Items(3), selectedIndex: 0, nameColumnWidth: 12);

            Assert.Equal("⌘", RowText.Of(screen, 0, 0, 1));
            Assert.Equal("/cmd0", RowText.Of(screen, 0, 2, 5));
            Assert.Equal("desc", RowText.Of(screen, 0, 14, 4));
            Assert.Equal(Cell.Blank, screen[5, 0]);
        });
    }

    /// <summary>padding=2：内缩量与图标列宽叠加（名称列 = padX + 图标列宽），上下 padding 各行同步生效。</summary>
    [Fact]
    public void Render_PaddingTwo_OffsetsCompoundWithIconColumn()
    {
        WithSpacing(2, 2, () =>
        {
            using var screen = new Screen(cols: 40, rows: 7);
            var box = new SuggestionBox();
            box.Render(screen, new Rect(0, 0, 40, 7), Theme.Dark, Items(3), selectedIndex: 0, nameColumnWidth: 12);

            Assert.Equal(Cell.Blank, screen[0, 0]);
            Assert.Equal(Cell.Blank, screen[1, 0]);
            Assert.Equal("⌘", RowText.Of(screen, 2, 2, 1));
            Assert.Equal("/cmd0", RowText.Of(screen, 2, 4, 5));
            Assert.Equal("desc", RowText.Of(screen, 2, 16, 4));
            Assert.Equal(Cell.Blank, screen[6, 0]);
        });
    }
}
