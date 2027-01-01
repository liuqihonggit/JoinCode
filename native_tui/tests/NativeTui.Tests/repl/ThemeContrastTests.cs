namespace NativeTui.Tests.Repl;

public sealed class ThemeContrastTests
{
    [Fact]
    public void LightTheme_TextAgainstCanvasBackground_MeetsWcagAaa()
    {
        Assert.NotNull(Theme.Light.CanvasBackground);
        var ratio = Theme.ContrastRatio(Theme.Light.Text, Theme.Light.CanvasBackground.Value);
        Assert.True(ratio >= 12.0, $"Expected WCAG AAA (>=12), got {ratio:F2}");
    }

    [Fact]
    public void DarkTheme_TextAgainstDarkTerminal_MeetsWcagAaa()
    {
        var ratio = Theme.ContrastRatio(Theme.Dark.Text, Color.FromRgb(12, 12, 12));
        Assert.True(ratio >= 12.0, $"Expected WCAG AAA (>=12), got {ratio:F2}");
    }

    [Fact]
    public void EnsureContrast_LiftsLowContrastBlackOnDarkBackground()
    {
        var darkBg = Color.FromRgb(12, 12, 12);
        var blackFg = Color.FromRgb(0, 0, 0);
        var fixedFg = Theme.EnsureContrast(blackFg, darkBg, minRatio: 4.5);
        Assert.True(Theme.ContrastRatio(fixedFg, darkBg) >= 4.5);
    }

    [Fact]
    public void LightTheme_RenderGuardrail_LiftsFaintSubtleTextToReadableContrast()
    {
        Assert.NotNull(Theme.Light.CanvasBackground);
        var canvasBg = Theme.Light.CanvasBackground.GetValueOrDefault();
        var faintSubtle = Theme.Light.Subtle;
        Assert.True(Theme.ContrastRatio(faintSubtle, canvasBg) < 3.0);
        var guarded = Theme.EnsureContrast(faintSubtle, canvasBg, minRatio: 3.0);
        Assert.True(Theme.ContrastRatio(guarded, canvasBg) >= 3.0);
    }

    [Fact]
    public void ReplView_DarkTheme_GuardrailLiftsLowContrastDimTextOnExpandedBlockBackground()
    {
        var lowContrastBg = Theme.Dark.ExpandedBlockBackground;
        var lowContrastFg = Theme.Dark.Subtle;
        Assert.True(Theme.ContrastRatio(lowContrastFg, lowContrastBg) < 3.0);

        var view = new ReplView();
        view.Messages.Add(new AssistantMessageItem("code block line"));
        using var screen = new Screen(60, 12);
        var dimStyleId = screen.Styles.GetOrAdd(new TextStyle { Foreground = lowContrastFg, Background = lowContrastBg, Dim = true });
        screen.WriteText(0, 0, "dim code", dimStyleId);

        view.Render(screen, Theme.Dark);

        var renderedCell = screen[0, 0];
        var renderedStyle = screen.Styles.Get(renderedCell.StyleId);
        Assert.True(Theme.ContrastRatio(renderedStyle.Foreground, renderedStyle.Background) >= 3.0);
    }

    [Fact]
    public void ReplView_ContrastGuardrail_SpaceCellDoesNotPoisonStyleCache()
    {
        var bg = Theme.Dark.ExpandedBlockBackground;
        var fg = Theme.Dark.Subtle;
        var view = new ReplView();
        view.Messages.Add(new AssistantMessageItem("   guarded"));
        using var screen = new Screen(60, 12);
        var styleId = screen.Styles.GetOrAdd(new TextStyle { Foreground = fg, Background = bg, Dim = true });
        screen.WriteText(0, 0, "   guarded", styleId);

        view.Render(screen, Theme.Dark);

        var letterStyle = screen.Styles.Get(screen[0, 3].StyleId);
        Assert.True(Theme.ContrastRatio(letterStyle.Foreground, letterStyle.Background) >= 3.0);
    }

    [Fact]
    public void ContrastRatio_SupportsAnsi256PaletteColors()
    {
        var ansiWhite = Color.FromAnsi256(15);
        var ansiBlack = Color.FromAnsi256(0);
        var ratio = Theme.ContrastRatio(ansiWhite, ansiBlack);
        Assert.True(ratio >= 15.0, $"Expected high contrast for Ansi256(15) vs Ansi256(0), got {ratio:F2}");
    }

    public static TheoryData<Theme> NewDarkPalettes => new()
    {
        Theme.DarkDaltonized,
        Theme.DarkAnsi,
        Theme.CatppuccinMocha,
        Theme.TokyoNight,
        Theme.Nord,
        Theme.RosePine,
        Theme.GruvboxDark,
    };

    public static TheoryData<Theme> NewLightPalettes => new()
    {
        Theme.LightDaltonized,
        Theme.LightAnsi,
        Theme.CatppuccinLatte,
        Theme.TokyoNightDay,
        Theme.NordLight,
        Theme.RosePineDawn,
        Theme.GruvboxLight,
    };

    [Theory]
    [MemberData(nameof(NewDarkPalettes))]
    public void NewDarkPalettes_TextAgainstDarkTerminal_MeetsWcagAaa(Theme theme)
    {
        var ratio = Theme.ContrastRatio(theme.Text, Color.FromRgb(12, 12, 12));
        Assert.True(ratio >= 12.0, $"Expected WCAG AAA (>=12), got {ratio:F2}");
    }

    [Theory]
    [MemberData(nameof(NewLightPalettes))]
    public void NewLightPalettes_HaveCanvasBackground(Theme theme)
    {
        Assert.NotNull(theme.CanvasBackground);
    }

    [Theory]
    [MemberData(nameof(NewLightPalettes))]
    public void NewLightPalettes_TextAgainstCanvasBackground_MeetsWcagAa(Theme theme)
    {
        // 自适应亮变体沿用官方调色板正文色，亮底对比度按 WCAG AA(>=4.5) 守底线；
        // AAA(>=12) 阈值仅内置 Light/Dark 纯黑/纯白主题要求（见 LightTheme_TextAgainstCanvasBackground_MeetsWcagAaa）。
        var canvasBg = theme.CanvasBackground.GetValueOrDefault();
        var ratio = Theme.ContrastRatio(theme.Text, canvasBg);
        Assert.True(ratio >= 4.5, $"Expected WCAG AA (>=4.5), got {ratio:F2}");
    }
}
