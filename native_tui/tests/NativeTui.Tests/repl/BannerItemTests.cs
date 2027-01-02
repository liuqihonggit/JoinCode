// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
namespace NativeTui.Tests.Repl;

/// <summary>
/// 启动 banner golden 测试 — 字标 + 信息列：
/// 默认档为半块字标「JCC」（3 行 17 列，行色沿主题渐变）+ gap 2 + 右列三行
/// （bold "jcc" + 默认空格 + dim "v{version}" / dim 模型·计费 / dim cwd）；
/// <c>JCC_TUI_BANNER=classic</c> 回退旧 clawd 图形（9 列 Box），该回退路径的信息列偏移与样式同样受守。
/// </summary>
public sealed class BannerItemTests
{
    /// <summary>默认档：进程内切换 banner 样式并在用完后恢复。</summary>
    private sealed class BannerScope : IDisposable
    {
        private readonly string? _previous = Environment.GetEnvironmentVariable("JCC_TUI_BANNER");
        private readonly string? _previousMargin = Environment.GetEnvironmentVariable("JCC_NO_BANNER_MARGIN");
        private readonly string? _previousIcons = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_BANNERITEM_INFOICONS");
        private readonly string? _previousBottomGap = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_SPACING_BANNERBOTTOMGAP");

        /// <param name="style">banner 样式；null = 默认档。</param>
        /// <param name="margin">是否保留上留白（内容契约测试关掉留白，直接断言三行内容）。</param>
        public BannerScope(string? style, bool margin = false) {
            Environment.SetEnvironmentVariable("JCC_TUI_BANNER", style);
            Environment.SetEnvironmentVariable("JCC_NO_BANNER_MARGIN", margin ? null : "1");
            // TASK418：既有位置/列位断言守旧布局 — 显式关闭信息列图标（默认开），图标列位另见 InputBanner418Tests。
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_BANNERITEM_INFOICONS", "0");
            // TASK422：既有高度/行位断言守旧布局 — 底部留白归零（默认 1 的呼吸节奏由 SpacingBannerMarkdown422Tests 覆盖）。
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SPACING_BANNERBOTTOMGAP", "0");
        }

        public void Dispose() {
            Environment.SetEnvironmentVariable("JCC_TUI_BANNER", _previous);
            Environment.SetEnvironmentVariable("JCC_NO_BANNER_MARGIN", _previousMargin);
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_BANNERITEM_INFOICONS", _previousIcons);
            Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SPACING_BANNERBOTTOMGAP", _previousBottomGap);
        }
    }

    [Fact]
    public void Render_WordmarkAndInfoColumn()
    {
        using var _ = new BannerScope(null);
        using var screen = new Screen(cols: 80, rows: 3);
        var banner = new BannerItem("2.1.303", "glm-4.7", "API 按量计费", @"C:\Users\54076");
        banner.Render(screen, new Rect(0, 0, 80, 3), Theme.Dark);

        // 字标 3 行 17 列，行色沿主题渐变（自上而下 = 色标首 → 尾）
        var colors = BannerItem.LogoRowColors(Theme.Dark, 3);
        Assert.Equal(colors[0], screen.Styles.Get(screen[0, 0].StyleId).Foreground);
        Assert.Equal(colors[1], screen.Styles.Get(screen[1, 0].StyleId).Foreground);
        Assert.Equal(colors[2], screen.Styles.Get(screen[2, 0].StyleId).Foreground);
        Assert.Equal(Theme.Dark.LogoGradient![0], colors[0]);
        Assert.Equal(Theme.Dark.LogoGradient![^1], colors[2]);
        Assert.NotEqual(colors[0], colors[2]);
        // gap 2 → 信息列 col 19
        Assert.Equal("jcc v2.1.303", RowText.Of(screen, 0, 19, 12));
        Assert.Equal("glm-4.7 · API 按量计费", RowText.Of(screen, 1, 19, 22));
        Assert.Equal(@"C:\Users\54076", RowText.Of(screen, 2, 19, 14));
        // 信息列样式：bold 名 + 默认空格 + dim 版本 / dim 模型行 / dim cwd
        var bold = screen.Styles.GetOrAdd(TuiTypography.Display(new TextStyle { Bold = true }, Theme.Dark));
        var dim = screen.Styles.GetOrAdd(TuiTypography.Secondary(new TextStyle { Dim = true }));
        Assert.Equal(bold, screen[0, 19].StyleId);
        Assert.Equal(0, screen[0, 22].StyleId);
        Assert.Equal(dim, screen[0, 23].StyleId);
        Assert.Equal(dim, screen[1, 19].StyleId);
        Assert.Equal(dim, screen[2, 19].StyleId);
    }

    [Fact]
    public void MeasureHeight_IsThreeRowsRegardlessOfWidth()
    {
        using var _ = new BannerScope(null);
        Assert.Equal(3, new BannerItem("1.0.0", "glm-4.7", "API 按量计费", "C:\\").MeasureHeight(width: 60));
    }

    /// <summary>上留白：默认多一行且内容下移一行（与上方启动行隔开）；高度不足以完整显示时留白让位保内容。</summary>
    [Fact]
    public void Render_TopMargin_DefaultAddsBlankRow_YieldsWhenHeightIsTight()
    {
        using var _ = new BannerScope(null, margin: true);
        var banner = new BannerItem("1.0.0", "m", "b", "C:\\");
        Assert.Equal(4, banner.MeasureHeight(width: 80));

        using var roomy = new Screen(cols: 80, rows: 4);
        banner.Render(roomy, new Rect(0, 0, 80, 4), Theme.Dark);
        Assert.Equal("", RowText.Of(roomy, 0, 0, 17).TrimEnd());
        Assert.StartsWith("▀▀▀▀█", RowText.Of(roomy, 1, 0, 17));

        using var tight = new Screen(cols: 80, rows: 3);
        banner.Render(tight, new Rect(0, 0, 80, 3), Theme.Dark);
        Assert.StartsWith("▀▀▀▀█", RowText.Of(tight, 0, 0, 17));
    }

    [Fact]
    public void Render_NarrowScreen_LogoYieldsInfoColumnStaysReadable()
    {
        using var _ = new BannerScope(null);
        using var screen = new Screen(cols: 20, rows: 3);
        var banner = new BannerItem("2.1.303", "glm-4.7", "API 按量计费", "C:\\wd");
        banner.Render(screen, new Rect(0, 0, 20, 3), Theme.Dark);
        // 放不下「字标 17 + 间距 2 + 最小信息列」→ 字标让位，信息列从 col 0 起且完整不截断
        Assert.Equal("jcc v2.1.303", RowText.Of(screen, 0, 0, 12));
        Assert.Equal("glm-4.7 · API 按量计", RowText.Of(screen, 1, 0, 20)); // 超出 20 列按既有 truncate 语义截断，不折行
    }

    /// <summary>未登录时首屏不得给出「按量计费」的可用性暗示 — 中性显示「未登录」，模型名保留。</summary>
    [Fact]
    public void Render_NotLoggedIn_ShowsNeutralStatus()
    {
        using var _ = new BannerScope(null);
        using var screen = new Screen(cols: 80, rows: 3);
        var banner = new BannerItem("2.1.303", "deepseek-v4-pro", "API 按量计费", @"C:\Users\54076") { LoggedIn = false };
        banner.Render(screen, new Rect(0, 0, 80, 3), Theme.Dark);

        Assert.Equal("deepseek-v4-pro · 未登录", RowText.Of(screen, 1, 19, 25).TrimEnd());
        Assert.DoesNotContain("按量计费", RowText.Of(screen, 1, 19, 40));
    }

    /// <summary>classic 回退：旧 clawd 图形 9 列 Box 与信息列偏移（col 11）不变 — 换默认字标不得弄坏回退路径。</summary>
    [Fact]
    public void Render_ClassicStyle_KeepsClawdArtAndInfoOffset()
    {
        using var _ = new BannerScope("classic");
        using var screen = new Screen(cols: 80, rows: 3);
        var banner = new BannerItem("2.1.303", "glm-4.7", "API 按量计费", @"C:\Users\54076");
        banner.Render(screen, new Rect(0, 0, 80, 3), Theme.Dark);

        var body = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.ClawdBody });
        var bodyOnBg = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.ClawdBody, Background = Theme.Dark.ClawdBackground });
        Assert.Equal(" ▐▛███▜▌", RowText.Of(screen, 0, 0, 8));
        Assert.Equal("▝▜█████▛▘", RowText.Of(screen, 1, 0, 9));
        Assert.Equal("  ▘▘ ▝▝  ", RowText.Of(screen, 2, 0, 9));
        Assert.Equal(body, screen[0, 7].StyleId);
        Assert.Equal(bodyOnBg, screen[0, 2].StyleId);
        Assert.Equal("jcc v2.1.303", RowText.Of(screen, 0, 11, 12));
        Assert.Equal(@"C:\Users\54076", RowText.Of(screen, 2, 11, 14));
    }
}
