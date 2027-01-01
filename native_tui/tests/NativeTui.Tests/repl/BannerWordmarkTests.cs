namespace NativeTui.Tests.Repl;

/// <summary>
/// 启动字标测试：像素位图 → 半块编码正确性、行渐变插值、窄终端降级与 banner 样式开关
/// （<c>JCC_TUI_BANNER</c> 三档、<c>JCC_NO_LOGO_GRADIENT</c> 二值）。
/// </summary>
public sealed class BannerWordmarkTests
{
    /// <summary>内容契约测试在无上留白下进行（留白另有专测），逐条设置/恢复避免环境变量串扰。</summary>
    private sealed class NoMarginScope : IDisposable
    {
        private readonly string? _previous = Environment.GetEnvironmentVariable("JCC_NO_BANNER_MARGIN");
        private readonly string? _previousIcons = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_BANNERITEM_INFOICONS");

        public NoMarginScope()
        {
            Environment.SetEnvironmentVariable("JCC_NO_BANNER_MARGIN", "1");
            // TASK418：既有列位断言守旧布局 — 显式关闭信息列图标（默认开）。
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_BANNERITEM_INFOICONS", "0");
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("JCC_NO_BANNER_MARGIN", _previous);
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_BANNERITEM_INFOICONS", _previousIcons);
        }
    }

    private static BannerItem Banner() => new("1.2.3", "m", "b", @"C:\w");

    [Fact]
    public void EncodeHalfBlocks_ProducesExpectedGlyphs()
    {
        // 两像素行 → 一个字符行：上=▀ 下=▄ 皆有=█ 皆无=空格
        var rows = BannerItem.EncodeHalfBlocks(["##.#", "#..#"]);

        Assert.Equal(["█▀ █"], rows);
    }

    [Fact]
    public void EncodeHalfBlocks_RaggedRows_ArePaddedNotCrash()
    {
        var rows = BannerItem.EncodeHalfBlocks(["###", "#"]);

        Assert.Equal(["█▀▀"], rows);
    }

    [Fact]
    public void Wordmark_IsThreeRows_OnlyBlockGlyphs_NoQuadrantBlocks()
    {
        var encoded = BannerItem.EncodeHalfBlocks([
            "##### ##### #####",
            "    # #   # #   #",
            "    # #     #    ",
            "    # #     #    ",
            "#   # #   # #   #",
            " ##   ###   ### ",
        ]);

        Assert.Equal(3, encoded.Length);
        Assert.All(encoded, row => Assert.Equal(17, row.Length));
        const string allowed = " █▀▄";
        Assert.All(encoded, row => Assert.All(row, c => Assert.True(allowed.Contains(c), $"字标含非半块字形 '{c}'")));
        // J 的竖笔在两个字符行里都应落在同一列（第 4 列），否则字母会错位
        Assert.Equal('█', encoded[0][4]);
        Assert.Equal('█', encoded[1][4]);
    }

    [Fact]
    public void LogoRowColors_InterpolatesAcrossRows_AndSingleColorWhenDisabled()
    {
        var previous = Environment.GetEnvironmentVariable("JCC_NO_LOGO_GRADIENT");
        try
        {
            Environment.SetEnvironmentVariable("JCC_NO_LOGO_GRADIENT", null);
            var gradient = BannerItem.LogoRowColors(Theme.Dark, 3);

            Environment.SetEnvironmentVariable("JCC_NO_LOGO_GRADIENT", "1");
            var flat = BannerItem.LogoRowColors(Theme.Dark, 3);

            var stops = Theme.Dark.LogoGradient;
            Assert.NotNull(stops);
            Assert.Equal(stops[0], gradient[0]);
            Assert.Equal(stops[^1], gradient[2]);
            Assert.Equal(3, gradient.Distinct().Count());
            Assert.All(flat, c => Assert.Equal(Theme.Dark.ClawdBody, c));
        }
        finally
        {
            Environment.SetEnvironmentVariable("JCC_NO_LOGO_GRADIENT", previous);
        }
    }

    [Fact]
    public void LogoRowColors_NoGradientStops_FallsBackToSingleColor()
    {
        var theme = Theme.Dark with { LogoGradient = null };

        Assert.All(BannerItem.LogoRowColors(theme, 3), c => Assert.Equal(Theme.Dark.ClawdBody, c));
    }

    /// <summary>铺画布底的主题（对比度护栏生效）其字标每行与画布底对比度须 ≥ 4.5，否则护栏会逐行改色、渐变断裂。
    /// 曾出现 Light 主题复用 Dark 色标，顶行青色对比度不足被拉成暗绿。不铺画布底的主题护栏不介入，不在此约束。</summary>
    [Fact]
    public void LogoRowColors_OnCanvasThemes_ClearContrastGuardrailWithoutRetint()
    {
        foreach (var theme in new[] { Theme.Dark, Theme.Light })
        {
            if (theme.CanvasBackground is not { } canvas)
            {
                continue; // 不铺画布底的主题护栏不介入
            }

            foreach (var rowColor in BannerItem.LogoRowColors(theme, 3))
            {
                Assert.True(Theme.ContrastRatio(rowColor, canvas) >= 4.5,
                    $"字标行色 ({rowColor.R},{rowColor.G},{rowColor.B}) 与画布底对比度 {Theme.ContrastRatio(rowColor, canvas):F2} < 4.5，会被护栏改色导致渐变断裂");
            }
        }
    }

    [Fact]
    public void Render_Wide_RowsUseGradient_Off_SkipsLogo_ClassicKeepsOldGlyphs()
    {
        var previous = Environment.GetEnvironmentVariable("JCC_TUI_BANNER");
        try
        {
            using var _margin = new NoMarginScope();
        using var wide = new Screen(cols: 100, rows: 3);
            Banner().Render(wide, new Rect(0, 0, 100, 3), Theme.Dark);
            var colors = new[] { wide[0, 0], wide[1, 0], wide[2, 0] }.Select(c => wide.Styles.Get(c.StyleId).Foreground).ToList();
            Assert.Equal(BannerItem.LogoRowColors(Theme.Dark, 3), colors);
            Assert.Equal("jcc", string.Concat(Enumerable.Range(19, 3).Select(c => wide[0, c].Value.ToString())));

            Environment.SetEnvironmentVariable("JCC_TUI_BANNER", "off");
            using var off = new Screen(cols: 100, rows: 3);
            Banner().Render(off, new Rect(0, 0, 100, 3), Theme.Dark);
            Assert.Equal("jcc", string.Concat(Enumerable.Range(0, 3).Select(c => off[0, c].Value.ToString())));

            Environment.SetEnvironmentVariable("JCC_TUI_BANNER", "classic");
            using var classic = new Screen(cols: 100, rows: 3);
            Banner().Render(classic, new Rect(0, 0, 100, 3), Theme.Dark);
            Assert.Equal('▐', classic[0, 1].Value.Value);
        }
        finally
        {
            Environment.SetEnvironmentVariable("JCC_TUI_BANNER", previous);
        }
    }

    [Fact]
    public void Render_TooNarrowForLogoWithInfo_KeepsInfoOnly_NoOverlap()
    {
        using var _margin = new NoMarginScope();
        using var narrow = new Screen(cols: 12, rows: 3);

        Banner().Render(narrow, new Rect(0, 0, 12, 3), Theme.Dark);

        Assert.Equal("jcc", string.Concat(Enumerable.Range(0, 3).Select(c => narrow[0, c].Value.ToString())));
        // 第 0 行标题右侧不应被块字形覆盖
        Assert.True(Enumerable.Range(3, 9).All(c => narrow[0, c].Value.Value is not ('█' or '▀' or '▄')));
        Assert.Equal("m · b", string.Concat(Enumerable.Range(0, 5).Select(c => narrow[1, c].Value.ToString())));
    }

    [Theory]
    [InlineData(46, false)] // logo 17 + 间距 2 + 最小信息列 28 = 47：差一列 logo 让位
    [InlineData(47, true)]  // 恰好放下
    public void Render_LogoThreshold_IsLogoPlusGapPlusMinInfo(int cols, bool expectLogo)
    {
        using var _margin = new NoMarginScope();
        using var screen = new Screen(cols: cols, rows: 3);

        Banner().Render(screen, new Rect(0, 0, cols, 3), Theme.Dark);

        Assert.Equal(expectLogo, screen[0, 0].Value.Value is '█' or '▀' or '▄');
    }
}
