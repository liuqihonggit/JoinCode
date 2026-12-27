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
        var canvasBg = Theme.Light.CanvasBackground!.Value;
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
}
