namespace NativeTui.Tests.Repl;

/// <summary>
/// 分区底色**可辨识度**门禁（TASK177）— TranscriptStylingTests 只锁了「两档底色不相等」，
/// 但"不相等"不等于"看得见"：第一版把工具结果 `rgb(48,72,82)`（色相 198°）与注入上下文
/// `rgb(52,58,78)`（色相 225°）放在一起 —— 数值上不同、单测全绿，真机上两块都是冷色深底，
/// 用户依旧分不清。可辨识性取决于**色相差 + 饱和 + 亮度对齐**这三件事，本组门禁把它们各自锁死：
/// ① 色相差 ≥ 60°（本机实测 27° 时肉眼不可辨，故阈值取两倍余量）；
/// ② 相对亮度差 ≤ 0.04（两块等重，谁也不抢谁，避免"亮度差冒充色相差"）；
/// ③ 与主题正文色的对比度 ≥ 7:1（WCAG AAA 正文级 — 上底色不得牺牲可读性）；
/// ④ 用户消息底色保持近中性（饱和 ≤ 12%），"人说的"是无彩色，"机器产出的"才有颜色。
/// 断言只读 Theme 常量，不截图 — 纯算术，跨平台稳定。
/// </summary>
public sealed class PaletteSeparationTests
{
    /// <summary>色相最小间隔（度）。</summary>
    private const double MinHueGap = 60.0;

    /// <summary>相对亮度最大差（两块等重）。</summary>
    private const double MaxLuminanceGap = 0.04;

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    [Theory]
    [MemberData(nameof(Themes))]
    public void ToolResultAndPromptBlocks_SeparateByHueNotByLightness(string themeName)
    {
        var theme = themeName == "Dark" ? Theme.Dark : Theme.Light;

        var hueGap = HueGap(theme.ExpandedBlockBackground, theme.PromptContextBackground);
        var luminanceGap = Math.Abs(
            RelativeLuminance(theme.ExpandedBlockBackground) - RelativeLuminance(theme.PromptContextBackground));

        Assert.True(
            hueGap >= MinHueGap,
            $"{themeName}: 工具结果与注入上下文的色相差只有 {hueGap:F0}°（要求 ≥ {MinHueGap:F0}°）— "
            + "深色终端上纯明度差不可辨，必须靠色相");
        Assert.True(
            luminanceGap <= MaxLuminanceGap,
            $"{themeName}: 两块底色相对亮度差 {luminanceGap:F3}（要求 ≤ {MaxLuminanceGap:F2}）— "
            + "亮度差过大等于用「更亮」冒充「不同分区」，读者只会觉得其中一块被强调");
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void BlockBackgrounds_KeepBodyTextContrastAboveAaa(string themeName)
    {
        var theme = themeName == "Dark" ? Theme.Dark : Theme.Light;

        foreach (var (name, background) in new (string, Color)[]
                 {
                     ("ExpandedBlockBackground", theme.ExpandedBlockBackground),
                     ("PromptContextBackground", theme.PromptContextBackground),
                     ("UserMessageBackground", theme.UserMessageBackground),
                     ("DiffAdded", theme.DiffAdded),
                     ("DiffRemoved", theme.DiffRemoved),
                 })
        {
            var ratio = ContrastRatio(background, theme.Text);
            Assert.True(ratio >= 7.0, $"{themeName}.{name} 与正文色对比度 {ratio:F1}:1 < 7:1（正文不可读）");
        }
    }

    [Fact]
    public void Dark_UserBlock_StaysNeutralWhileMachineBlocksCarryColor()
    {
        var userSaturation = Saturation(Theme.Dark.UserMessageBackground);
        Assert.True(userSaturation <= 0.12, $"用户消息底色饱和 {userSaturation:P0} 过高 — 应保持中性灰");

        Assert.True(Saturation(Theme.Dark.ExpandedBlockBackground) >= 0.20, "工具结果底色应带明确色相");
        Assert.True(Saturation(Theme.Dark.PromptContextBackground) >= 0.20, "注入上下文底色应带明确色相");
    }

    /// <summary>色相差（环形，取 0~180°）。</summary>
    private static double HueGap(Color a, Color b)
    {
        var gap = Math.Abs(Hue(a) - Hue(b)) % 360.0;
        return gap > 180.0 ? 360.0 - gap : gap;
    }

    private static double Hue(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        if (delta <= 0.0001)
        {
            return 0.0;
        }

        double hue;
        if (max == r)
        {
            hue = 60 * (((g - b) / delta) % 6);
        }
        else if (max == g)
        {
            hue = 60 * (((b - r) / delta) + 2);
        }
        else
        {
            hue = 60 * (((r - g) / delta) + 4);
        }

        return (hue + 360) % 360;
    }

    private static double Saturation(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        if (max <= 0.0001)
        {
            return 0.0;
        }

        // 深色/浅色端都按 HSL 定义（裸色度）：单看"有没有颜色"足够，不必管明度权重
        var lightness = (max + min) / 2;
        var delta = max - min;
        return delta / (1 - Math.Abs((2 * lightness) - 1));
    }

    /// <summary>WCAG 相对亮度。</summary>
    private static double RelativeLuminance(Color color)
    {
        static double Channel(byte value)
        {
            var c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));
    }

    private static double ContrastRatio(Color a, Color b)
    {
        var la = RelativeLuminance(a);
        var lb = RelativeLuminance(b);
        var (hi, lo) = la >= lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }
}
