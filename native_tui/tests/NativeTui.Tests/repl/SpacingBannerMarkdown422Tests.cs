namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK422 留白/呼吸感专项 — B 组：首屏 banner 底部留白（<see cref="TuiSpacing.BannerBottomGap"/>）
/// 与 Markdown 顶层块间空行（<see cref="TuiSpacing.MarkdownBlockGap"/>）。
/// 两个 token 均走环境变量覆盖 + try/finally 还原；覆盖 0、默认（yml 1）与 N=2 三档分支。
/// </summary>
public sealed class SpacingBannerMarkdown422Tests
{
    /// <summary>banner 版本/模型/计费/目录 fixture（确定性）。</summary>
    private static BannerItem Banner() => new("2.1.303", "glm-4.7", "API 按量计费", @"C:\Users\54076");

    /// <summary>构造无样式文本段。</summary>
    private static MarkdownSegment Seg(string text) => new(text, MarkdownStyle.None);

    /// <summary>拼接一行全部段的纯文本。</summary>
    private static string PlainText(IReadOnlyList<MarkdownSegment> line) =>
        string.Concat(line.Select(static segment => segment.Text));

    /// <summary>按固定宽度布局文档并取各行纯文本。</summary>
    private static string[] LayoutRows(MarkdownDocument doc) =>
        MarkdownLayout.Layout(doc, 80).Select(PlainText).ToArray();

    /// <summary>
    /// 环境变量临时覆盖作用域 — 进入时写入、Dispose 还原到原值（null = 删除覆盖回到 yml 默认），避免测试间串扰。
    /// </summary>
    private sealed class EnvScope : IDisposable
    {
        private readonly string _name;
        private readonly string? _previous;

        /// <param name="name">环境变量名。</param>
        /// <param name="value">覆盖值；null = 删除覆盖。</param>
        public EnvScope(string name, string? value)
        {
            _name = name;
            _previous = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(_name, _previous);
    }

    // —— BannerBottomGap：首屏 banner 底部留白 ——

    /// <summary>默认档（yml 默认 1）：上留白关闭时高度 = 3 内容行 + 1 底部预留行。</summary>
    [Fact]
    public void MeasureHeight_BannerBottomGapDefaultOne_AddsOneReservedRow()
    {
        using var margin = new EnvScope("JCC_NO_BANNER_MARGIN", "1");
        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.BannerBottomGap"), null);

        Assert.Equal(4, Banner().MeasureHeight(60));
    }

    /// <summary>上留白开启时：1 上留白 + 3 内容 + 1 底留白，底留白与上留白叠加不互相挤占。</summary>
    [Fact]
    public void MeasureHeight_BannerBottomGap_ComposesWithTopMargin()
    {
        using var margin = new EnvScope("JCC_NO_BANNER_MARGIN", null);
        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.BannerBottomGap"), null);

        Assert.Equal(5, Banner().MeasureHeight(60));
    }

    /// <summary>底留白置 0：逐字节回到旧高度（上留白关闭 = 3 行）。</summary>
    [Fact]
    public void MeasureHeight_BannerBottomGapZero_FallsBackToOldHeight()
    {
        using var margin = new EnvScope("JCC_NO_BANNER_MARGIN", "1");
        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.BannerBottomGap"), "0");

        Assert.Equal(3, Banner().MeasureHeight(60));
    }

    /// <summary>底留白置 2：预留 2 行呼吸间距（3 内容 + 2 底留白）。</summary>
    [Fact]
    public void MeasureHeight_BannerBottomGapTwo_ReservesTwoRows()
    {
        using var margin = new EnvScope("JCC_NO_BANNER_MARGIN", "1");
        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.BannerBottomGap"), "2");

        Assert.Equal(5, Banner().MeasureHeight(60));
    }

    /// <summary>CardBorder 档：底留白叠加在 5 行卡片高度之上；置 0 时回到卡片旧高度 5。</summary>
    [Fact]
    public void MeasureHeight_CardBorder_ReservesBottomGapOnTopOfCardFrame()
    {
        using var margin = new EnvScope("JCC_NO_BANNER_MARGIN", "1");
        using var card = new EnvScope(TuiParams.EnvNameOf("BannerItem.CardBorder"), "1");

        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.BannerBottomGap"), "1");
        Assert.Equal(6, Banner().MeasureHeight(60));

        using var gapZero = new EnvScope(TuiParams.EnvNameOf("Spacing.BannerBottomGap"), "0");
        Assert.Equal(5, Banner().MeasureHeight(60));
    }

    /// <summary>底留白行只占位不画字符：内容三行有字，预留行整行空白。</summary>
    [Fact]
    public void Render_BottomGapRowsAreBlank_NoCharactersPainted()
    {
        using var margin = new EnvScope("JCC_NO_BANNER_MARGIN", "1");
        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.BannerBottomGap"), "1");
        using var screen = new Screen(cols: 80, rows: 4);

        Banner().Render(screen, new Rect(0, 0, 80, 4), Theme.Dark);

        Assert.NotEqual(string.Empty, RowText.Of(screen, 0, 0, 17).TrimEnd());
        Assert.NotEqual(string.Empty, RowText.Of(screen, 2, 0, 17).TrimEnd());
        Assert.Equal(string.Empty, RowText.Of(screen, 3, 0, 80).TrimEnd());
    }

    /// <summary>frame 高度不足时底留白让位：三行内容照常画出，不被预留行挤掉。</summary>
    [Fact]
    public void Render_TightFrame_BottomGapYieldsForContent()
    {
        using var margin = new EnvScope("JCC_NO_BANNER_MARGIN", "1");
        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.BannerBottomGap"), "1");
        using var screen = new Screen(cols: 80, rows: 3);

        Banner().Render(screen, new Rect(0, 0, 80, 3), Theme.Dark);

        Assert.NotEqual(string.Empty, RowText.Of(screen, 2, 0, 17).TrimEnd());
    }

    // —— MarkdownBlockGap：Markdown 顶层块间空行 ——

    /// <summary>默认档（yml 默认 1）：顶层两块之间保留 1 个空行（与既有节奏逐字节一致）。</summary>
    [Fact]
    public void Layout_MarkdownBlockGapDefaultOne_KeepsOneBlankLine()
    {
        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.MarkdownBlockGap"), null);
        var doc = new MarkdownDocument(
        [
            new MarkdownParagraph([Seg("para")]),
            new MarkdownCode("txt", "code"),
        ]);

        Assert.Equal(["para", "", "code"], LayoutRows(doc));
    }

    /// <summary>块间空行置 0：顶层块紧贴，不再插空行。</summary>
    [Fact]
    public void Layout_MarkdownBlockGapZero_NoBlankLineBetweenBlocks()
    {
        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.MarkdownBlockGap"), "0");
        var doc = new MarkdownDocument(
        [
            new MarkdownParagraph([Seg("para")]),
            new MarkdownCode("txt", "code"),
        ]);

        Assert.Equal(["para", "code"], LayoutRows(doc));
    }

    /// <summary>块间空行置 2：顶层两块之间插 2 个空行。</summary>
    [Fact]
    public void Layout_MarkdownBlockGapTwo_TwoBlankLinesBetweenBlocks()
    {
        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.MarkdownBlockGap"), "2");
        var doc = new MarkdownDocument(
        [
            new MarkdownParagraph([Seg("para")]),
            new MarkdownCode("txt", "code"),
        ]);

        Assert.Equal(["para", "", "", "code"], LayoutRows(doc));
    }

    /// <summary>三个顶层块：每对相邻块之间都插 2 个空行（块数 > 1 的一般情形）。</summary>
    [Fact]
    public void Layout_MarkdownBlockGapTwo_ThreeBlocks_HaveTwoBlankLinesBetweenEach()
    {
        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.MarkdownBlockGap"), "2");
        var doc = new MarkdownDocument(
        [
            new MarkdownParagraph([Seg("a")]),
            new MarkdownParagraph([Seg("b")]),
            new MarkdownParagraph([Seg("c")]),
        ]);

        Assert.Equal(["a", "", "", "b", "", "", "c"], LayoutRows(doc));
    }

    /// <summary>引用块内子块不受顶层 gap 影响：两个段落连续排列，中间不空行。</summary>
    [Fact]
    public void Layout_MarkdownBlockGap_DoesNotSplitQuoteChildren()
    {
        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.MarkdownBlockGap"), "2");
        var doc = new MarkdownDocument(
        [
            new MarkdownQuote(
            [
                new MarkdownParagraph([Seg("aaa")]),
                new MarkdownParagraph([Seg("bbb")]),
            ]),
        ]);

        Assert.Equal(["▎ aaa", "▎ bbb"], LayoutRows(doc));
    }

    /// <summary>列表各项是同一顶层块的子块，不受顶层 gap 影响：两项连续排列。</summary>
    [Fact]
    public void Layout_MarkdownBlockGap_DoesNotSplitListItems()
    {
        using var gap = new EnvScope(TuiParams.EnvNameOf("Spacing.MarkdownBlockGap"), "2");
        var doc = new MarkdownDocument(
        [
            new MarkdownList(false, 0,
            [
                new MarkdownListItem([new MarkdownParagraph([Seg("first")])]),
                new MarkdownListItem([new MarkdownParagraph([Seg("second")])]),
            ]),
        ]);

        Assert.Equal(["- first", "- second"], LayoutRows(doc));
    }
}
