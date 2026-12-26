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
        var canvasBg = Theme.Light.CanvasBackground!.Value;
        var faintSubtle = Theme.Light.Subtle;
        Assert.True(Theme.ContrastRatio(faintSubtle, canvasBg) < 3.0);
        var guarded = Theme.EnsureContrast(faintSubtle, canvasBg, minRatio: 3.0);
        Assert.True(Theme.ContrastRatio(guarded, canvasBg) >= 3.0);
    }
}
