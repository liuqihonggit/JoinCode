namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK418 输入框 + banner 美化测试 — 忙态边框流光（P-02）、模式标签/忙态占位（P-05）、
/// 整框圆角样式档（P-06）、信息列图标（P-04/C-28 InfoIcons）、圆角欢迎卡片框（P-04/C-28 CardBorder）。
/// 开关走环境变量 + TuiParams 属性（每次读取，不做静态缓存，测试间可切）。
/// </summary>
public sealed class InputBanner418Tests
{
    private const int FrameX = 0;
    private const int FrameY = 0;

    private const string EnvBorderShimmer = "JCC_TUI_PARAM_PROMPTINPUTBOX_BORDERSHIMMER";
    private const string EnvShimmerPeriod = "JCC_TUI_PARAM_PROMPTINPUTBOX_BORDERSHIMMERPERIODMS";
    private const string EnvModeLabel = "JCC_TUI_PARAM_PROMPTINPUTBOX_MODELABEL";
    private const string EnvInfoIcons = "JCC_TUI_PARAM_BANNERITEM_INFOICONS";
    private const string EnvCardBorder = "JCC_TUI_PARAM_BANNERITEM_CARDBORDER";
    private const string EnvInputBorder = "JCC_TUI_INPUT_BORDER";
    private const string EnvNoMargin = "JCC_NO_BANNER_MARGIN";

    /// <summary>环境变量开关作用域 — 进入时设置、Dispose 时逐条还原，避免串扰其他测试。
    /// TASK422：本文件为 TASK418 旧布局 golden 断言，作用域内把新接通的两个间距 token（banner 底部留白、输入框内部 padding）归零，
    /// 旧基线逐字节保留；默认 1 的呼吸节奏由 422 专测覆盖。</summary>
    private sealed class ParamScope : IDisposable
    {
        private readonly Dictionary<string, string?> _previous = new();

        public ParamScope(params (string Env, string? Value)[] overrides)
        {
            // TASK422 旧基线归零：banner 底留白（MeasureHeight 不加行）、输入框左右 padding（列位贴边）。
            Pin("JCC_TUI_PARAM_SPACING_BANNERBOTTOMGAP", "0");
            Pin("JCC_TUI_PARAM_SPACING_INPUTPADDINGX", "0");
            foreach (var (env, value) in overrides)
            {
                Pin(env, value);
            }
        }

        /// <summary>记录原值并写入覆盖值；同一环境变量重复覆盖时以首次原值为准，Dispose 统一还原。</summary>
        private void Pin(string env, string? value)
        {
            if (!_previous.ContainsKey(env))
            {
                _previous[env] = Environment.GetEnvironmentVariable(env);
            }

            Environment.SetEnvironmentVariable(env, value);
        }

        public void Dispose()
        {
            foreach (var pair in _previous)
            {
                Environment.SetEnvironmentVariable(pair.Key, pair.Value);
            }
        }
    }

    // —— P-02 忙态边框流光 ——

    [Fact]
    public void BusyShimmerOn_BorderColorLiesBetweenPromptAndShimmer()
    {
        using var scope = new ParamScope((EnvBorderShimmer, "1"), (EnvShimmerPeriod, "2000"));
        using var screen = new Screen(cols: 40, rows: 3);
        var box = new PromptInputBox();

        // 半周期（500/2000）→ 脉冲中点，色值落在 PromptBorder 与 PromptBorderShimmer 之间
        box.Render(screen, new Rect(FrameX, FrameY, 40, 3), Theme.Dark, "", cursorCol: 0, busy: true, animTimeMs: 500);

        var fg = screen.Styles.Get(screen[FrameY, FrameX].StyleId).Foreground;
        Assert.Equal(ColorKind.Rgb, fg.Kind);
        Assert.NotEqual(Theme.Dark.PromptBorder, fg);
        Assert.NotEqual(Theme.Dark.PromptBorderShimmer, fg);
        AssertColorBetween(fg, Theme.Dark.PromptBorder, Theme.Dark.PromptBorderShimmer);
    }

    [Fact]
    public void BusyShimmerOff_BorderStaysStaticPromptBorder()
    {
        using var scope = new ParamScope((EnvBorderShimmer, "0"));
        using var screen = new Screen(cols: 40, rows: 3);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(FrameX, FrameY, 40, 3), Theme.Dark, "", cursorCol: 0, busy: true, animTimeMs: 500);

        var fg = screen.Styles.Get(screen[FrameY, FrameX].StyleId).Foreground;
        Assert.Equal(Theme.Dark.PromptBorder, fg);
    }

    [Fact]
    public void Idle_BorderStaysStaticPromptBorderEvenWhenShimmerOn()
    {
        using var scope = new ParamScope((EnvBorderShimmer, "1"), (EnvShimmerPeriod, "2000"));
        using var screen = new Screen(cols: 40, rows: 3);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(FrameX, FrameY, 40, 3), Theme.Dark, "hi", cursorCol: 2, busy: false, animTimeMs: 500);

        var fg = screen.Styles.Get(screen[FrameY, FrameX].StyleId).Foreground;
        Assert.Equal(Theme.Dark.PromptBorder, fg);
    }

    [Fact]
    public void ReducedMotion_BorderStaysStaticPromptBorder()
    {
        using var scope = new ParamScope((EnvBorderShimmer, "1"), (EnvShimmerPeriod, "2000"));
        using var screen = new Screen(cols: 40, rows: 3);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(FrameX, FrameY, 40, 3), Theme.Dark, "", cursorCol: 0, busy: true, animTimeMs: 500, reduceMotion: true);

        var fg = screen.Styles.Get(screen[FrameY, FrameX].StyleId).Foreground;
        Assert.Equal(Theme.Dark.PromptBorder, fg);
    }

    [Fact]
    public void BusyBashMode_BorderKeepsDimPromptBorder()
    {
        using var scope = new ParamScope((EnvBorderShimmer, "1"));
        using var screen = new Screen(cols: 40, rows: 3);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(FrameX, FrameY, 40, 3), Theme.Dark, "", cursorCol: 0, busy: true, inputMode: InputMode.Bash, animTimeMs: 500);

        var style = screen.Styles.Get(screen[FrameY, FrameX].StyleId);
        Assert.True(style.Dim);
        Assert.Equal(Theme.Dark.PromptBorder, style.Foreground);
    }

    // —— P-05 模式标签 + 忙态占位 ——

    [Fact]
    public void BusyEmptyInput_ShowsStatusPlaceholder()
    {
        using var scope = new ParamScope((EnvModeLabel, "1"));
        using var screen = new Screen(cols: 40, rows: 3);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(FrameX, FrameY, 40, 3), Theme.Dark, "", cursorCol: 0, busy: true);

        Assert.Contains("正在生成… · Esc 打断", RowText.Of(screen, FrameY + 1, PromptInputBox.PromptWidth + 1, 30));
    }

    [Fact]
    public void IdleEmptyInput_ShowsLegacyPlaceholder()
    {
        using var scope = new ParamScope((EnvModeLabel, "1"));
        using var screen = new Screen(cols: 60, rows: 3);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(FrameX, FrameY, 60, 3), Theme.Dark, "", cursorCol: 0, busy: false);

        Assert.Contains("输入消息，Enter 发送 · / 命令 · ? 快捷键", RowText.Of(screen, FrameY + 1, PromptInputBox.PromptWidth + 1, 57));
    }

    [Fact]
    public void ModeLabelOff_BusyShowsNoStatusPlaceholder()
    {
        using var scope = new ParamScope((EnvModeLabel, "0"));
        using var screen = new Screen(cols: 40, rows: 3);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(FrameX, FrameY, 40, 3), Theme.Dark, "", cursorCol: 0, busy: true);

        Assert.DoesNotContain("正在生成", RowText.Of(screen, FrameY + 1, 0, 40));
    }

    [Fact]
    public void BashMode_ShowsBashLabelOnTopRule()
    {
        using var scope = new ParamScope((EnvModeLabel, "1"));
        using var screen = new Screen(cols: 40, rows: 3);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(FrameX, FrameY, 40, 3), Theme.Dark, "hi", cursorCol: 2, inputMode: InputMode.Bash);

        Assert.Equal("bash", RowText.Of(screen, FrameY, 36, 4));
        var labelStyle = screen.Styles.Get(screen[FrameY, 36].StyleId);
        Assert.Equal(Theme.Dark.BashBorder, labelStyle.Foreground);
    }

    [Fact]
    public void PromptMode_NoModeLabelOnTopRule()
    {
        using var scope = new ParamScope((EnvModeLabel, "1"));
        using var screen = new Screen(cols: 40, rows: 3);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(FrameX, FrameY, 40, 3), Theme.Dark, "hi", cursorCol: 2);

        Assert.Equal(new Rune('─'), screen[FrameY, 36].Value);
        Assert.Equal(new Rune('─'), screen[FrameY, 39].Value);
    }

    // —— P-06 整框圆角样式档 ——

    [Fact]
    public void RoundStyle_DrawsCornerCharsAndIndentedContent()
    {
        using var scope = new ParamScope((EnvInputBorder, "round"));
        using var screen = new Screen(cols: 40, rows: 3);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(FrameX, FrameY, 40, 3), Theme.Dark, "hi", cursorCol: 2);

        Assert.Equal(new Rune('╭'), screen[FrameY, FrameX].Value);
        Assert.Equal(new Rune('╮'), screen[FrameY, 39].Value);
        Assert.Equal(new Rune('╰'), screen[FrameY + 2, FrameX].Value);
        Assert.Equal(new Rune('╯'), screen[FrameY + 2, 39].Value);
        Assert.Equal(new Rune('│'), screen[FrameY + 1, FrameX].Value);
        Assert.Equal(new Rune('│'), screen[FrameY + 1, 39].Value);
        // 文本区缩进 1 列：❯ 在 col 1，文本在 col 3
        Assert.Equal(new Rune('❯'), screen[FrameY + 1, FrameX + 1].Value);
        Assert.Equal(new Rune('h'), screen[FrameY + 1, FrameX + 3].Value);
    }

    [Fact]
    public void PlainStyle_DefaultKeepsFullWidthRules()
    {
        using var scope = new ParamScope((EnvInputBorder, null));
        using var screen = new Screen(cols: 40, rows: 3);
        var box = new PromptInputBox();

        box.Render(screen, new Rect(FrameX, FrameY, 40, 3), Theme.Dark, "hi", cursorCol: 2);

        Assert.Equal(new Rune('─'), screen[FrameY, FrameX].Value);
        Assert.Equal(new Rune('─'), screen[FrameY, 39].Value);
        Assert.Equal(new Rune('─'), screen[FrameY + 2, FrameX].Value);
        Assert.Equal(new Rune('❯'), screen[FrameY + 1, FrameX].Value);
    }

    // —— P-04/C-28 Banner 信息列图标 ——

    [Fact]
    public void InfoIconsOn_IconColumnAndTextOffset()
    {
        using var scope = new ParamScope((EnvInfoIcons, "1"), (EnvNoMargin, "1"));
        using var screen = new Screen(cols: 80, rows: 3);
        var banner = new BannerItem("2.1.303", "glm-4.7", "API 按量计费", @"C:\Users\54076");

        banner.Render(screen, new Rect(0, 0, 80, 3), Theme.Dark);

        // 字标 17 + gap 2 → 信息列 col 19；图标 col 19，文本 col 21
        Assert.Equal("✱", RowText.Of(screen, 0, 19, 1));
        Assert.Equal("jcc v2.1.303", RowText.Of(screen, 0, 21, 12));
        Assert.Equal("◆", RowText.Of(screen, 1, 19, 1));
        Assert.Equal("glm-4.7 · API 按量计费", RowText.Of(screen, 1, 21, 22));
        Assert.Equal("▸", RowText.Of(screen, 2, 19, 1));
        Assert.Equal(@"C:\Users\54076", RowText.Of(screen, 2, 21, 14));
    }

    [Fact]
    public void InfoIconsOff_TextAtLegacyPosition()
    {
        using var scope = new ParamScope((EnvInfoIcons, "0"), (EnvNoMargin, "1"));
        using var screen = new Screen(cols: 80, rows: 3);
        var banner = new BannerItem("2.1.303", "glm-4.7", "API 按量计费", @"C:\Users\54076");

        banner.Render(screen, new Rect(0, 0, 80, 3), Theme.Dark);

        Assert.Equal("jcc v2.1.303", RowText.Of(screen, 0, 19, 12));
        Assert.Equal("glm-4.7 · API 按量计费", RowText.Of(screen, 1, 19, 22));
    }

    // —— P-04/C-28 Banner 圆角卡片框 ——

    [Fact]
    public void CardBorderOn_MeasureHeightIsPlusTwo()
    {
        using var scope = new ParamScope((EnvCardBorder, "1"), (EnvNoMargin, "1"));
        var banner = new BannerItem("1.0.0", "glm-4.7", "API 按量计费", "C:\\");

        Assert.Equal(5, banner.MeasureHeight(width: 60));
    }

    [Fact]
    public void CardBorderOn_DrawsCornersAndInnerIndent()
    {
        using var scope = new ParamScope((EnvCardBorder, "1"), (EnvInfoIcons, "0"), (EnvNoMargin, "1"));
        using var screen = new Screen(cols: 80, rows: 5);
        var banner = new BannerItem("2.1.303", "glm-4.7", "API 按量计费", @"C:\Users\54076");

        banner.Render(screen, new Rect(0, 0, 80, 5), Theme.Dark);

        Assert.Equal(new Rune('╭'), screen[0, 0].Value);
        Assert.Equal(new Rune('╮'), screen[0, 79].Value);
        Assert.Equal(new Rune('╰'), screen[4, 0].Value);
        Assert.Equal(new Rune('╯'), screen[4, 79].Value);
        Assert.Equal(new Rune('│'), screen[2, 0].Value);
        Assert.Equal(new Rune('│'), screen[2, 79].Value);
        // 内容内缩 1 列：logo 起于 col 1，信息列起于 col 20（1 + 字标 17 + gap 2）
        Assert.Equal(new Rune('▀'), screen[1, 1].Value);
        Assert.Equal("jcc", RowText.Of(screen, 1, 20, 3));
    }

    [Fact]
    public void CardBorderOn_NarrowScreen_DegradesToNoFrame()
    {
        using var scope = new ParamScope((EnvCardBorder, "1"), (EnvNoMargin, "1"));
        var banner = new BannerItem("1.0.0", "m", "b", "C:\\");

        Assert.Equal(3, banner.MeasureHeight(width: 3));

        using var screen = new Screen(cols: 3, rows: 3);
        banner.Render(screen, new Rect(0, 0, 3, 3), Theme.Dark);
        Assert.NotEqual(new Rune('╭'), screen[0, 0].Value);
    }

    [Fact]
    public void CardBorderOff_MeasureHeightIsThree()
    {
        using var scope = new ParamScope((EnvCardBorder, "0"), (EnvNoMargin, "1"));
        var banner = new BannerItem("1.0.0", "glm-4.7", "API 按量计费", "C:\\");

        Assert.Equal(3, banner.MeasureHeight(width: 60));
    }

    /// <summary>断言实际 RGB 色逐分量落在 from/to 闭区间内。</summary>
    private static void AssertColorBetween(Color actual, Color from, Color to)
    {
        Assert.InRange(actual.R, Math.Min(from.R, to.R), Math.Max(from.R, to.R));
        Assert.InRange(actual.G, Math.Min(from.G, to.G), Math.Max(from.G, to.G));
        Assert.InRange(actual.B, Math.Min(from.B, to.B), Math.Max(from.B, to.B));
    }
}
