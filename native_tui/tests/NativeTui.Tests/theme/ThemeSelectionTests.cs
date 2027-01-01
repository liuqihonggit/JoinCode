namespace NativeTui.Tests.ThemeTests;

/// <summary>
/// 主题选择测试 — 对齐基准 theme.ts THEME_NAMES 清单序 + getTheme 解析语义：
/// 名称精确匹配、无效名回退 Dark；daltonized/ansi 四名命中各自色板；
/// 五套自适应主题按终端深浅/时段取暗/亮变体。
/// Assert.Same 验证静态单例身份（Resolve 零分配 — 不 new 色板）。
/// </summary>
public sealed class ThemeSelectionTests
{
    [Fact]
    public void Names_TwelveEntries_BaselineOrder()
    {
        string[] expected =
        [
            "auto",
            "dark",
            "light",
            "light-daltonized",
            "dark-daltonized",
            "light-ansi",
            "dark-ansi",
            "catppuccin",
            "tokyo-night",
            "nord",
            "rose-pine",
            "gruvbox",
        ];
        // auto 收编清单首位（十二名，对齐引擎侧 ThemeCommand）
        Assert.Equal(expected, ThemeSelection.Names);
    }

    [Fact]
    public void Names_MatchNameConstants()
    {
        // 名称常量与清单同源锁定（防清单与常量两套硬编码漂移）
        Assert.Equal(12, ThemeSelection.Names.Count);
        Assert.Contains(ThemeSelection.AutoName, ThemeSelection.Names);
        Assert.Contains(ThemeSelection.DarkName, ThemeSelection.Names);
        Assert.Contains(ThemeSelection.LightName, ThemeSelection.Names);
        Assert.Contains(ThemeSelection.LightDaltonizedName, ThemeSelection.Names);
        Assert.Contains(ThemeSelection.DarkDaltonizedName, ThemeSelection.Names);
        Assert.Contains(ThemeSelection.LightAnsiName, ThemeSelection.Names);
        Assert.Contains(ThemeSelection.DarkAnsiName, ThemeSelection.Names);
        Assert.Contains(ThemeSelection.CatppuccinName, ThemeSelection.Names);
        Assert.Contains(ThemeSelection.TokyoNightName, ThemeSelection.Names);
        Assert.Contains(ThemeSelection.NordName, ThemeSelection.Names);
        Assert.Contains(ThemeSelection.RosePineName, ThemeSelection.Names);
        Assert.Contains(ThemeSelection.GruvboxName, ThemeSelection.Names);
    }

    [Fact]
    public void Resolve_Dark_ReturnsDarkSingleton()
    {
        Assert.Same(Theme.Dark, ThemeSelection.Resolve(ThemeSelection.DarkName));
    }

    [Fact]
    public void Resolve_Light_ReturnsLightSingleton()
    {
        Assert.Same(Theme.Light, ThemeSelection.Resolve(ThemeSelection.LightName));
    }

    [Fact]
    public void Resolve_DaltonizedAndAnsi_ReturnsConcretePalettes()
    {
        Assert.Same(Theme.LightDaltonized, ThemeSelection.Resolve(ThemeSelection.LightDaltonizedName));
        Assert.Same(Theme.DarkDaltonized, ThemeSelection.Resolve(ThemeSelection.DarkDaltonizedName));
        Assert.Same(Theme.LightAnsi, ThemeSelection.Resolve(ThemeSelection.LightAnsiName));
        Assert.Same(Theme.DarkAnsi, ThemeSelection.Resolve(ThemeSelection.DarkAnsiName));
    }

    [Theory]
    [InlineData(ThemeSelection.CatppuccinName, nameof(Theme.CatppuccinMocha), nameof(Theme.CatppuccinLatte))]
    [InlineData(ThemeSelection.TokyoNightName, nameof(Theme.TokyoNight), nameof(Theme.TokyoNightDay))]
    [InlineData(ThemeSelection.NordName, nameof(Theme.Nord), nameof(Theme.NordLight))]
    [InlineData(ThemeSelection.RosePineName, nameof(Theme.RosePine), nameof(Theme.RosePineDawn))]
    [InlineData(ThemeSelection.GruvboxName, nameof(Theme.GruvboxDark), nameof(Theme.GruvboxLight))]
    public void Resolve_Adaptive_NightReturnsDarkVariant(string name, string darkProperty, string lightProperty)
    {
        // 夜间（小时 20、终端背景未知）→ 暗变体
        var dark = ReadTheme(darkProperty);
        var light = ReadTheme(lightProperty);
        Assert.Same(dark, ThemeSelection.Resolve(name, hour: 20, terminalIsLight: null));
        Assert.Same(light, ThemeSelection.Resolve(name, hour: 12, terminalIsLight: null));
    }

    [Theory]
    [InlineData(ThemeSelection.CatppuccinName, nameof(Theme.CatppuccinMocha), nameof(Theme.CatppuccinLatte))]
    [InlineData(ThemeSelection.TokyoNightName, nameof(Theme.TokyoNight), nameof(Theme.TokyoNightDay))]
    [InlineData(ThemeSelection.NordName, nameof(Theme.Nord), nameof(Theme.NordLight))]
    [InlineData(ThemeSelection.RosePineName, nameof(Theme.RosePine), nameof(Theme.RosePineDawn))]
    [InlineData(ThemeSelection.GruvboxName, nameof(Theme.GruvboxDark), nameof(Theme.GruvboxLight))]
    public void Resolve_Adaptive_TerminalBackgroundOverridesHour(string name, string darkProperty, string lightProperty)
    {
        var dark = ReadTheme(darkProperty);
        var light = ReadTheme(lightProperty);
        // 终端浅色优先于时段：夜间浅色终端 → 亮变体；白天深色终端 → 暗变体
        Assert.Same(light, ThemeSelection.Resolve(name, hour: 20, terminalIsLight: true));
        Assert.Same(dark, ThemeSelection.Resolve(name, hour: 12, terminalIsLight: false));
    }

    private static Theme ReadTheme(string propertyName) =>
        Assert.IsType<Theme>(typeof(Theme).GetProperty(propertyName)?.GetValue(null));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("solarized")]
    [InlineData("Dark")]
    [InlineData("LIGHT")]
    public void Resolve_UnknownOrNull_FallsBackToDark(string? name)
    {
        // 基准 getTheme 精确 switch：大小写不匹配落 default → Dark
        Assert.Same(Theme.Dark, ThemeSelection.Resolve(name));
    }

    [Fact]
    public void Resolve_EveryListedName_NeverReturnsNull()
    {
        foreach (var name in ThemeSelection.Names)
        {
            Assert.NotNull(ThemeSelection.Resolve(name));
        }
    }
}
