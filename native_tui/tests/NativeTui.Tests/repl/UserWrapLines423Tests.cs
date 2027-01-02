namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK423 用户消息长文本/多行折行测试 — 开关 <c>Message.UserWrapLines</c>（默认 1）：
/// 显式 \n / \r\n 拆成独立正文行，段内按显示列宽软折（CJK 逐字断、英文按空白、超长 token 硬断不丢内容），
/// 续行缩进对齐正文列；<see cref="UserMessageItem.MeasureHeight"/> 与实际渲染行数同源；
/// 开关 0 逐字节回退旧单行（换行折叠空格 + 右缘裁剪）。开关经环境变量覆盖，用例前后还原。
/// </summary>
public sealed class UserWrapLines423Tests
{
    /// <summary>用户消息折行开关环境变量名。</summary>
    private const string WrapLinesEnv = "JCC_TUI_PARAM_MESSAGE_USERWRAPLINES";

    private static void WithSwitch(string value, Action body)
    {
        var previous = Environment.GetEnvironmentVariable(WrapLinesEnv);
        try
        {
            Environment.SetEnvironmentVariable(WrapLinesEnv, value);
            body();
        }
        finally
        {
            Environment.SetEnvironmentVariable(WrapLinesEnv, previous);
        }
    }

    /// <summary>40/60/80 列长 ASCII：测高随列宽变化，折行后正文字符不丢。</summary>
    [Theory]
    [InlineData(40, 3)]
    [InlineData(60, 3)]
    [InlineData(80, 2)]
    public void LongAscii_WrapsByColumnWidth(int cols, int expectedHeight)
    {
        var item = new UserMessageItem(new string('a', 60));
        Assert.Equal(expectedHeight, item.MeasureHeight(cols));

        using var screen = new Screen(cols: cols, rows: expectedHeight + 1);
        item.Render(screen, new Rect(0, 0, cols, expectedHeight), Theme.Dark);

        var joined = string.Concat(
            Enumerable.Range(1, expectedHeight - 1)
                .Select(row => RowText.Of(screen, row, 2, cols - 2).TrimEnd()));
        Assert.Equal(new string('a', 60), joined);
    }

    /// <summary>40 列长文本首行填满正文列（帧宽 40 - 前缀 2 - 右留白 1 = 37），余下字符续到第二行（右缘不裁剪）。</summary>
    [Fact]
    public void LongText_40Cols_BodyRowsSplitAtRightEdge()
    {
        using var screen = new Screen(cols: 40, rows: 4);
        var item = new UserMessageItem(new string('a', 60));

        item.Render(screen, new Rect(0, 0, 40, 3), Theme.Dark);

        Assert.Equal(new string('a', 37), RowText.Of(screen, 1, 2, 37));
        Assert.Equal(new string('a', 23), RowText.Of(screen, 2, 2, 23));
    }

    /// <summary>显式换行（含 CRLF）拆成独立正文行，续行与首行正文列对齐。</summary>
    [Fact]
    public void MultilineText_ExplicitNewline_SplitsIntoRows()
    {
        using var screen = new Screen(cols: 40, rows: 4);
        var item = new UserMessageItem("first line\r\nsecond line");

        Assert.Equal(3, item.MeasureHeight(40));
        item.Render(screen, new Rect(0, 0, 40, 3), Theme.Dark);

        Assert.Equal($"{Figures.Pointer} first line", RowText.Of(screen, 1, 0, 12));
        Assert.Equal("second line", RowText.Of(screen, 2, 2, 11));
    }

    /// <summary>CJK 按显示宽度折行（双宽字符占 2 列），折后字符不丢。</summary>
    [Fact]
    public void CjkText_WrapsByDisplayWidth_ContentPreserved()
    {
        var text = string.Concat(Enumerable.Repeat("中", 10));
        var item = new UserMessageItem(text);

        Assert.Equal(5, item.MeasureHeight(10));
        using var screen = new Screen(cols: 10, rows: 6);
        item.Render(screen, new Rect(0, 0, 10, 5), Theme.Dark);

        var joined = string.Concat(
            Enumerable.Range(1, 4)
                .Select(row => RowText.Of(screen, row, 2, 7).TrimEnd()));
        Assert.Equal(text, joined);
    }

    /// <summary>无空格超长 token 硬切：折行后内容完整，不被右缘裁掉尾部。</summary>
    [Fact]
    public void LongToken_HardSplit_NoContentLost()
    {
        var token = new string('x', 40);
        var item = new UserMessageItem(token);

        Assert.Equal(4, item.MeasureHeight(20));
        using var screen = new Screen(cols: 20, rows: 5);
        item.Render(screen, new Rect(0, 0, 20, 4), Theme.Dark);

        var joined = string.Concat(
            Enumerable.Range(1, 3)
                .Select(row => RowText.Of(screen, row, 2, 17).TrimEnd()));
        Assert.Equal(token, joined);
    }

    /// <summary>测高与实际渲染正文行数一致（40/60/80 列），滚动区后续消息不压叠。</summary>
    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    [InlineData(80)]
    public void MeasureHeight_MatchesRenderedRowCount(int cols)
    {
        var text = "alpha beta gamma delta epsilon zeta eta theta iota kappa lambda mu nu xi omicron pi rho sigma";
        var item = new UserMessageItem(text);
        var height = item.MeasureHeight(cols);

        using var screen = new Screen(cols: cols, rows: height + 1);
        item.Render(screen, new Rect(0, 0, cols, height), Theme.Dark);

        var rendered = 0;
        for (var row = 1; row < height; row++)
        {
            if (RowText.Of(screen, row, 2, cols - 2).TrimEnd().Length > 0)
            {
                rendered++;
            }
        }

        Assert.Equal(height - 1, rendered);
    }

    /// <summary>开关 0：回退旧单行 — 换行折叠空格、高度 2、第二正文行为空。</summary>
    [Fact]
    public void SwitchOff_FallsBackToSingleLine()
    {
        WithSwitch("0", () =>
        {
            using var screen = new Screen(cols: 30, rows: 3);
            var item = new UserMessageItem("a\nb");

            Assert.Equal(2, item.MeasureHeight(30));
            item.Render(screen, new Rect(0, 1, 30, 2), Theme.Dark);

            Assert.Equal(new Rune('a'), screen[2, 2].Value);
            Assert.Equal(new Rune(' '), screen[2, 3].Value);
            Assert.Equal(new Rune('b'), screen[2, 4].Value);
            Assert.Equal(new Rune(' '), screen[3, 2].Value);
        });
    }

    /// <summary>折行后每一正文行都铺满 hover 底色；首行 ❯ 前缀仍带 hover 底。</summary>
    [Fact]
    public void HoverBackground_FillsAllWrappedRows()
    {
        using var screen = new Screen(cols: 40, rows: 4);
        var item = new UserMessageItem(new string('a', 60)) { IsHovered = true };

        item.Render(screen, new Rect(0, 0, 40, 3), Theme.Dark);

        var hoverBg = Theme.Dark.UserMessageBackgroundHover;
        var fill = screen.Styles.GetOrAdd(new TextStyle { Background = hoverBg });
        Assert.Equal(fill, screen[1, 39].StyleId);
        Assert.Equal(fill, screen[2, 39].StyleId);

        var pointer = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Suggestion, Bold = true, Background = hoverBg });
        Assert.Equal(pointer, screen[1, 0].StyleId);
    }

    /// <summary>空文本：占 margin 1 + 正文 1 行，首行画 ❯ 前缀，不抛异常。</summary>
    [Fact]
    public void EmptyText_RendersSingleBodyRow()
    {
        var item = new UserMessageItem(string.Empty);

        Assert.Equal(2, item.MeasureHeight(40));
        using var screen = new Screen(cols: 40, rows: 2);
        item.Render(screen, new Rect(0, 0, 40, 2), Theme.Dark);

        Assert.Equal(new Rune(Figures.Pointer[0]), screen[1, 0].Value);
    }

    /// <summary>折行路径保留 ultrathink 彩虹高亮：命中词逐字符 7 色循环。</summary>
    [Fact]
    public void UltrathinkTrigger_RetainedOnWrappedRow()
    {
        using var screen = new Screen(cols: 40, rows: 1);
        MessageRenderer.RenderUser(screen, new Rect(0, 0, 40, 1), Theme.Dark, "use ultrathink now");

        var bg = Theme.Dark.UserMessageBackground;
        var rainbow = new[]
        {
            Theme.Dark.RainbowRed, Theme.Dark.RainbowOrange, Theme.Dark.RainbowYellow,
            Theme.Dark.RainbowGreen, Theme.Dark.RainbowBlue, Theme.Dark.RainbowIndigo,
            Theme.Dark.RainbowViolet,
        };
        for (var i = 0; i < 10; i++)
        {
            var expected = screen.Styles.GetOrAdd(new TextStyle { Foreground = rainbow[i % 7], Background = bg });
            Assert.Equal(expected, screen[0, 6 + i].StyleId);
        }
    }
}
