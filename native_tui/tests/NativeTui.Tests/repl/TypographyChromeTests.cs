namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK426 — ANSI 排版层级（Typography Chrome）测试：覆盖 Banner 品牌名/元信息、输入框提示符/占位、
/// Footer 活跃模式/次要信息、对话框焦点项/次要文本在排版开关默认开启时的样式映射；并逐条验证
/// <c>Typography.Hierarchy / DisplayTitles / BoldEmphasis / DimSecondary / ItalicAccent</c> 归零后
/// 逐字节回退旧样式。环境变量经作用域 try/finally 还原，不串扰其他测试。
/// 几何/文案/折行/命中测试不在本文件断言（归既有组件测试）。
/// </summary>
public sealed class TypographyChromeTests
{
    private const string EnvHierarchy = "JCC_TUI_PARAM_TYPOGRAPHY_HIERARCHY";
    private const string EnvDisplayTitles = "JCC_TUI_PARAM_TYPOGRAPHY_DISPLAYTITLES";
    private const string EnvBold = "JCC_TUI_PARAM_TYPOGRAPHY_BOLDEMPHASIS";
    private const string EnvDim = "JCC_TUI_PARAM_TYPOGRAPHY_DIMSECONDARY";
    private const string EnvItalic = "JCC_TUI_PARAM_TYPOGRAPHY_ITALICACCENT";
    private const string EnvBannerBottomGap = "JCC_TUI_PARAM_SPACING_BANNERBOTTOMGAP";
    private const string EnvInputPaddingX = "JCC_TUI_PARAM_SPACING_INPUTPADDINGX";
    private const string EnvBannerStyle = "JCC_TUI_BANNER";
    private const string EnvNoMargin = "JCC_NO_BANNER_MARGIN";
    private const string EnvInfoIcons = "JCC_TUI_PARAM_BANNERITEM_INFOICONS";

    /// <summary>排版开关作用域 — 进入 Pin、Dispose 逐条还原（未覆盖项保持原值）。
    /// 间距/图标/留白归零对齐既有旧基线测试，列位不被 TASK418/422 布局扰动。</summary>
    private sealed class TypeScope : IDisposable
    {
        private readonly Dictionary<string, string?> _previous = new();

        public TypeScope(params (string Env, string? Value)[] overrides)
        {
            Pin(EnvBannerBottomGap, "0");
            Pin(EnvInputPaddingX, "0");
            Pin(EnvBannerStyle, null);
            Pin(EnvNoMargin, "1");
            Pin(EnvInfoIcons, "0");
            foreach (var (env, value) in overrides)
            {
                Pin(env, value);
            }
        }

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

    private static TextStyle StyleOf(Screen screen, int row, int col) =>
        screen.Styles.Get(screen[row, col].StyleId);

    // —— 默认开启（全 1）映射 ——

    [Fact]
    public void Banner_DefaultsOn_BrandIsDisplayMetaIsSecondary()
    {
        using var scope = new TypeScope();
        using var screen = new Screen(cols: 80, rows: 3);
        var banner = new BannerItem("2.1.303", "glm-4.7", "API 按量计费", @"C:\Users\54076");
        banner.Render(screen, new Rect(0, 0, 80, 3), Theme.Dark);

        // 品牌名 jcc：Display（Bold + 品牌 Claude 色）。
        var brand = StyleOf(screen, 0, 19);
        Assert.True(brand.Bold);
        Assert.Equal(Theme.Dark.Claude, brand.Foreground);

        // 版本 / 模型行 / cwd：Secondary（dim）。
        Assert.True(StyleOf(screen, 0, 23).Dim);
        Assert.True(StyleOf(screen, 1, 19).Dim);
        Assert.True(StyleOf(screen, 2, 19).Dim);
    }

    [Fact]
    public void Input_DefaultsOn_PromptStrongPlaceholderHintLabelStrong()
    {
        using var screen = new Screen(cols: 60, rows: 3);
        var box = new PromptInputBox();
        box.Render(screen, new Rect(0, 0, 60, 3), Theme.Dark, "", cursorCol: 0);

        var prompt = StyleOf(screen, 1, PromptInputBox.ContentPaddingX);
        Assert.True(prompt.Bold);
        Assert.Equal(Color.Default, prompt.Foreground);

        // 占位提示：Hint（dim + italic）。
        var placeholder = StyleOf(screen, 1, PromptInputBox.ContentPaddingX + PromptInputBox.PromptWidth + 1);
        Assert.True(placeholder.Dim);
        Assert.True(placeholder.Italic);
    }

    [Fact]
    public void Footer_DefaultsOn_ActiveModeStrongSecondaryHintDim()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        var footer = new FooterBar();
        footer.Render(screen, new Rect(0, 0, 60, 1), Theme.Dark, new FooterState { Mode = PermissionMode.Plan });

        var mode = StyleOf(screen, 0, 0);
        Assert.True(mode.Bold);
        Assert.Equal(Theme.Dark.PlanMode, mode.Foreground);

        using var screenAuto = new Screen(cols: 60, rows: 1);
        var footerAuto = new FooterBar();
        footerAuto.Render(screenAuto, new Rect(0, 0, 60, 1), Theme.Dark, new FooterState());
        Assert.True(StyleOf(screenAuto, 0, 0).Dim);
    }

    [Fact]
    public void Dialog_DefaultsOn_FocusStrongSecondaryDim()
    {
        using var screen = new Screen(cols: 40, rows: 10);
        var dialog = new QuickOpenDialog(["README.md", "src/Program.cs"]);
        dialog.Render(screen, new Rect(0, 0, 40, 10), Theme.Dark);

        // TASK418 命中高亮占用 Bold — 焦点行保留 Suggestion 前景 + SelectionBg 底色，不整行加粗。
        var focus = StyleOf(screen, 5, 1);
        Assert.False(focus.Bold);
        Assert.Equal(Theme.Dark.Suggestion, focus.Foreground);
        Assert.Equal(Theme.Dark.SelectionBg, focus.Background);
    }

    // —— 开关回退 ——

    [Fact]
    public void HierarchyOff_RestoresLegacyStylesAcrossChrome()
    {
        using var scope = new TypeScope((EnvHierarchy, "0"));

        var banner = new BannerItem("2.1.303", "glm-4.7", "API 按量计费", @"C:\Users\54076");
        using var bannerScreen = new Screen(cols: 80, rows: 3);
        banner.Render(bannerScreen, new Rect(0, 0, 80, 3), Theme.Dark);

        // 品牌名回退旧 Bold（无品牌色）；元信息回退旧 dim。
        var brand = StyleOf(bannerScreen, 0, 19);
        Assert.True(brand.Bold);
        Assert.Equal(Color.Default, brand.Foreground);
        Assert.True(StyleOf(bannerScreen, 1, 19).Dim);

        var box = new PromptInputBox();
        using var inputScreen = new Screen(cols: 60, rows: 3);
        box.Render(inputScreen, new Rect(0, 0, 60, 3), Theme.Dark, "", cursorCol: 0);

        var prompt = StyleOf(inputScreen, 1, PromptInputBox.ContentPaddingX);
        Assert.False(prompt.Bold);
        Assert.Equal(Color.Default, prompt.Foreground);
        var placeholder = StyleOf(inputScreen, 1, PromptInputBox.ContentPaddingX + PromptInputBox.PromptWidth + 1);
        Assert.True(placeholder.Dim);
        Assert.False(placeholder.Italic);

        var footer = new FooterBar();
        using var footerScreen = new Screen(cols: 60, rows: 1);
        footer.Render(footerScreen, new Rect(0, 0, 60, 1), Theme.Dark, new FooterState { Mode = PermissionMode.Plan });
        var mode = StyleOf(footerScreen, 0, 0);
        Assert.False(mode.Bold);
        Assert.Equal(Theme.Dark.PlanMode, mode.Foreground);

        using var dialogScreen = new Screen(cols: 40, rows: 10);
        var dialog = new QuickOpenDialog(["README.md", "src/Program.cs"]);
        dialog.Render(dialogScreen, new Rect(0, 0, 40, 10), Theme.Dark);
        var focus = StyleOf(dialogScreen, 5, 1);
        Assert.False(focus.Bold);
        Assert.Equal(Theme.Dark.Suggestion, focus.Foreground);
    }

    [Fact]
    public void DisplayTitlesOff_BannerBrandKeepsBoldLosesBrandColor()
    {
        using var scope = new TypeScope((EnvDisplayTitles, "0"));
        using var screen = new Screen(cols: 80, rows: 3);
        var banner = new BannerItem("2.1.303", "glm-4.7", "API 按量计费", @"C:\Users\54076");
        banner.Render(screen, new Rect(0, 0, 80, 3), Theme.Dark);

        var brand = StyleOf(screen, 0, 19);
        Assert.True(brand.Bold);
        Assert.Equal(Color.Default, brand.Foreground);
    }

    [Fact]
    public void BoldEmphasisOff_StrongElementsLoseBold()
    {
        using var scope = new TypeScope((EnvBold, "0"));

        var box = new PromptInputBox();
        using var inputScreen = new Screen(cols: 60, rows: 3);
        box.Render(inputScreen, new Rect(0, 0, 60, 3), Theme.Dark, "", cursorCol: 0);
        Assert.False(StyleOf(inputScreen, 1, PromptInputBox.ContentPaddingX).Bold);

        var footer = new FooterBar();
        using var footerScreen = new Screen(cols: 60, rows: 1);
        footer.Render(footerScreen, new Rect(0, 0, 60, 1), Theme.Dark, new FooterState { Mode = PermissionMode.Plan });
        Assert.False(StyleOf(footerScreen, 0, 0).Bold);

        using var dialogScreen = new Screen(cols: 40, rows: 10);
        var dialog = new QuickOpenDialog(["README.md", "src/Program.cs"]);
        dialog.Render(dialogScreen, new Rect(0, 0, 40, 10), Theme.Dark);
        Assert.False(StyleOf(dialogScreen, 5, 1).Bold);
    }

    [Fact]
    public void DimSecondaryOff_SecondaryKeepsLegacyDim()
    {
        // DimSecondary 只在基础样式未带 Dim 时叠加；旧基线本就 Dim=true，关闭开关后逐字节回退旧样式（Dim 保留）。
        using var scope = new TypeScope((EnvDim, "0"));

        var banner = new BannerItem("2.1.303", "glm-4.7", "API 按量计费", @"C:\Users\54076");
        using var bannerScreen = new Screen(cols: 80, rows: 3);
        banner.Render(bannerScreen, new Rect(0, 0, 80, 3), Theme.Dark);
        Assert.True(StyleOf(bannerScreen, 1, 19).Dim);

        var footer = new FooterBar();
        using var footerScreen = new Screen(cols: 60, rows: 1);
        footer.Render(footerScreen, new Rect(0, 0, 60, 1), Theme.Dark, new FooterState());
        Assert.True(StyleOf(footerScreen, 0, 0).Dim);
    }

    [Fact]
    public void ItalicAccentOff_HintElementsLoseItalicKeepDim()
    {
        using var scope = new TypeScope((EnvItalic, "0"));

        var box = new PromptInputBox();
        using var inputScreen = new Screen(cols: 60, rows: 3);
        box.Render(inputScreen, new Rect(0, 0, 60, 3), Theme.Dark, "", cursorCol: 0);
        var placeholder = StyleOf(inputScreen, 1, PromptInputBox.ContentPaddingX + PromptInputBox.PromptWidth + 1);
        Assert.False(placeholder.Italic);
        Assert.True(placeholder.Dim);
    }
}
