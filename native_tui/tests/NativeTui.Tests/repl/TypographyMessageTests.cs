namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK426 排版层级 — 消息流 Typographic Hierarchy 测试：
/// 用户指针 / 助手圆点 / 工具名 / 工具参数 / 思考态在 <c>Typography.Hierarchy=1</c> 下的样式差异，
/// 以及 <c>Hierarchy=0</c> / <c>ItalicAccent=0</c> / <c>BoldEmphasis=0</c> / <c>DimSecondary=0</c> 回退旧样式。
/// 样式只经 <see cref="NativeTui.Core.TuiTypography"/> helper 受控；环境变量用例前后 try/finally 还原。
/// </summary>
public sealed class TypographyMessageTests
{
    private const string HierarchyEnv = "JCC_TUI_PARAM_TYPOGRAPHY_HIERARCHY";
    private const string BoldEnv = "JCC_TUI_PARAM_TYPOGRAPHY_BOLDEMPHASIS";
    private const string DimEnv = "JCC_TUI_PARAM_TYPOGRAPHY_DIMSECONDARY";
    private const string ItalicEnv = "JCC_TUI_PARAM_TYPOGRAPHY_ITALICACCENT";

    [Fact]
    public void UserPointer_Enabled_StrongSuggestionAccent()
    {
        using var screen = new Screen(cols: 20, rows: 1);
        MessageRenderer.RenderUser(screen, new Rect(0, 0, 20, 1), Theme.Dark, "hi");

        var pointer = screen.Styles.Get(screen[0, 0].StyleId);
        Assert.Equal(Theme.Dark.Suggestion, pointer.Foreground);
        Assert.True(pointer.Bold);
        Assert.Equal(Theme.Dark.UserMessageBackground, pointer.Background);

        var body = screen.Styles.Get(screen[0, 2].StyleId);
        Assert.Equal(Theme.Dark.Text, body.Foreground);
        Assert.False(body.Bold);
    }

    [Fact]
    public void AssistantBullet_Enabled_ClaudeStrong()
    {
        using var screen = new Screen(cols: 20, rows: 1);
        MessageRenderer.RenderAssistant(screen, new Rect(0, 0, 20, 1), Theme.Dark, "hello");

        var bullet = screen.Styles.Get(screen[0, 0].StyleId);
        Assert.Equal(Theme.Dark.Claude, bullet.Foreground);
        Assert.True(bullet.Bold);

        var body = screen.Styles.Get(screen[0, 2].StyleId);
        Assert.Equal(Theme.Dark.Text, body.Foreground);
        Assert.False(body.Bold);
    }

    [Fact]
    public void ToolCall_Enabled_NameStrong_ArgsSecondary()
    {
        using var screen = new Screen(cols: 40, rows: 1);
        MessageRenderer.RenderToolCall(screen, new Rect(0, 0, 40, 1), Theme.Dark, "Read", "src/main.rs");

        var name = screen.Styles.Get(screen[0, 2].StyleId);
        Assert.True(name.Bold);

        var args = screen.Styles.Get(screen[0, 6].StyleId);
        Assert.True(args.Dim);
        Assert.False(args.Bold);
    }

    [Fact]
    public void ThinkingExpanded_Enabled_HintDimItalic()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        MessageRenderer.RenderExpandedThinkingContent(screen, new Rect(0, 0, 60, 1), Theme.Dark, "plain thought");

        var hint = screen.Styles.Get(screen[0, 7].StyleId);
        Assert.True(hint.Dim);
        Assert.True(hint.Italic);
        Assert.Equal(Theme.Dark.ExpandedBlockBackground, hint.Background);
    }

    [Fact]
    public void ThinkingInline_BoldSegment_KeepsGrammarFlags()
    {
        using var screen = new Screen(cols: 60, rows: 1);
        MessageRenderer.RenderExpandedThinkingContent(screen, new Rect(0, 0, 60, 1), Theme.Dark, "see **bold**");

        // "see " 占 col 7-10，bold 段起 col 11；段样式保留 Bold + 叠 Dim 基调，不斜体化。
        var boldSegment = screen.Styles.Get(screen[0, 11].StyleId);
        Assert.True(boldSegment.Bold);
        Assert.True(boldSegment.Dim);
        Assert.False(boldSegment.Italic);
    }

    [Fact]
    public void Hierarchy_Disabled_FallsBackToLegacyStyles()
    {
        var previousHierarchy = Environment.GetEnvironmentVariable(HierarchyEnv);
        try
        {
            Environment.SetEnvironmentVariable(HierarchyEnv, "0");

            using var screen = new Screen(cols: 40, rows: 3);
            MessageRenderer.RenderUser(screen, new Rect(0, 0, 40, 1), Theme.Dark, "hi");
            MessageRenderer.RenderAssistant(screen, new Rect(0, 1, 40, 1), Theme.Dark, "hello");
            MessageRenderer.RenderToolCall(screen, new Rect(0, 2, 40, 1), Theme.Dark, "Read", "src/main.rs");

            var pointer = screen.Styles.Get(screen[0, 0].StyleId);
            Assert.Equal(Theme.Dark.Subtle, pointer.Foreground);
            Assert.False(pointer.Bold);

            var bullet = screen.Styles.Get(screen[1, 0].StyleId);
            Assert.Equal(Theme.Dark.Text, bullet.Foreground);
            Assert.False(bullet.Bold);

            var name = screen.Styles.Get(screen[2, 2].StyleId);
            Assert.False(name.Bold);
            var args = screen.Styles.Get(screen[2, 6].StyleId);
            Assert.False(args.Dim);

            using var thinking = new Screen(cols: 60, rows: 1);
            MessageRenderer.RenderExpandedThinkingContent(thinking, new Rect(0, 0, 60, 1), Theme.Dark, "plain thought");
            var plain = thinking.Styles.Get(thinking[0, 7].StyleId);
            Assert.False(plain.Dim);
            Assert.False(plain.Italic);
            Assert.Equal(Theme.Dark.ExpandedBlockBackground, plain.Background);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HierarchyEnv, previousHierarchy);
        }
    }

    [Fact]
    public void ItalicAccent_Disabled_ThinkingKeepsDimOnly()
    {
        var previousItalic = Environment.GetEnvironmentVariable(ItalicEnv);
        try
        {
            Environment.SetEnvironmentVariable(ItalicEnv, "0");

            using var screen = new Screen(cols: 60, rows: 1);
            MessageRenderer.RenderExpandedThinkingContent(screen, new Rect(0, 0, 60, 1), Theme.Dark, "plain thought");

            var hint = screen.Styles.Get(screen[0, 7].StyleId);
            Assert.True(hint.Dim);
            Assert.False(hint.Italic);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ItalicEnv, previousItalic);
        }
    }

    [Fact]
    public void BoldEmphasis_Disabled_StrongSegmentsNotBold()
    {
        var previousBold = Environment.GetEnvironmentVariable(BoldEnv);
        try
        {
            Environment.SetEnvironmentVariable(BoldEnv, "0");

            using var screen = new Screen(cols: 40, rows: 3);
            MessageRenderer.RenderUser(screen, new Rect(0, 0, 40, 1), Theme.Dark, "hi");
            MessageRenderer.RenderAssistant(screen, new Rect(0, 1, 40, 1), Theme.Dark, "hello");
            MessageRenderer.RenderToolCall(screen, new Rect(0, 2, 40, 1), Theme.Dark, "Read", "src/main.rs");

            Assert.False(screen.Styles.Get(screen[0, 0].StyleId).Bold);
            Assert.False(screen.Styles.Get(screen[1, 0].StyleId).Bold);
            Assert.False(screen.Styles.Get(screen[2, 2].StyleId).Bold);
        }
        finally
        {
            Environment.SetEnvironmentVariable(BoldEnv, previousBold);
        }
    }

    [Fact]
    public void DimSecondary_Disabled_ArgsAndThinkingNotDim()
    {
        var previousDim = Environment.GetEnvironmentVariable(DimEnv);
        try
        {
            Environment.SetEnvironmentVariable(DimEnv, "0");

            using var screen = new Screen(cols: 40, rows: 1);
            MessageRenderer.RenderToolCall(screen, new Rect(0, 0, 40, 1), Theme.Dark, "Read", "src/main.rs");
            var args = screen.Styles.Get(screen[0, 6].StyleId);
            Assert.False(args.Dim);

            using var thinking = new Screen(cols: 60, rows: 1);
            MessageRenderer.RenderExpandedThinkingContent(thinking, new Rect(0, 0, 60, 1), Theme.Dark, "plain thought");
            var plain = thinking.Styles.Get(thinking[0, 7].StyleId);
            Assert.False(plain.Dim);
            Assert.True(plain.Italic);
        }
        finally
        {
            Environment.SetEnvironmentVariable(DimEnv, previousDim);
        }
    }
}
