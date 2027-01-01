namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK418 P-16/P-17 渲染开关测试 — 工具调用行分类图标前缀（<c>MessageRenderer.ToolIcons</c>，默认 0）
/// 与 diff 弱化档底色（<c>MessageRenderer.DiffDimmedBackground</c>，默认 0）。
/// 开关经环境变量覆盖（<c>JCC_TUI_PARAM_*</c>），每条用例前后还原，避免串扰；
/// 关闭路径逐字节对齐现状（● 圆点 / DiffAdded、DiffRemoved 满行底色）。
/// </summary>
public sealed class ToolRender418Tests
{
    /// <summary>环境变量名 — key 大写下划线（对齐 <see cref="TuiParams.EnvNameOf"/>）。</summary>
    private const string ToolIconsEnv = "JCC_TUI_PARAM_MESSAGERENDERER_TOOLICONS";

    /// <summary>diff 弱化档底色开关环境变量名。</summary>
    private const string DimmedDiffEnv = "JCC_TUI_PARAM_MESSAGERENDERER_DIFFDIMMEDBACKGROUND";

    [Fact]
    public void ToolIcons_Disabled_FallsBackToLegacyBulletAndLayout()
    {
        // 默认（开关 0）：现状 `● Read(src/main.rs)`，圆点占 col0、空格 col1、名字恒从 col2 起。
        using var screen = new Screen(cols: 40, rows: 1);

        MessageRenderer.RenderToolCall(screen, new Rect(0, 0, 40, 1), Theme.Dark, "Read", "src/main.rs");

        Assert.Equal("●", RowText.Of(screen, 0, 0, 1));
        Assert.Equal(" ", RowText.Of(screen, 0, 1, 1));
        Assert.Equal("Read", RowText.Of(screen, 0, 2, 4));
        Assert.Equal(new Rune('('), screen[0, 6].Value);
    }

    [Theory]
    [InlineData("Read", "▤")]
    [InlineData("read", "▤")]
    [InlineData("Grep", "◎")]
    [InlineData("Glob", "◎")]
    [InlineData("Edit", "✎")]
    [InlineData("Write", "✎")]
    [InlineData("NotebookEdit", "✎")]
    [InlineData("Create", "✎")]
    [InlineData("Update", "✎")]
    [InlineData("Bash", "$")]
    [InlineData("Tmux", "$")]
    [InlineData("WebFetch", "↗")]
    [InlineData("WebSearch", "↗")]
    [InlineData("Agent", "⑂")]
    [InlineData("Task", "✓")]
    public void ToolIcons_On_KnownCategoriesRenderMappedIcon(string toolName, string expectedIcon)
    {
        var previous = Environment.GetEnvironmentVariable(ToolIconsEnv);
        try
        {
            Environment.SetEnvironmentVariable(ToolIconsEnv, "1");
            using var screen = new Screen(cols: 40, rows: 1);

            MessageRenderer.RenderToolCall(screen, new Rect(0, 0, 40, 1), Theme.Dark, toolName, "summary");

            // 图标 1 列 + 空格 1 列 = 前缀 2 列，名字仍从 col2 起（参数列位不被挤压）。
            Assert.Equal(expectedIcon, RowText.Of(screen, 0, 0, 1));
            Assert.Equal(" ", RowText.Of(screen, 0, 1, 1));
            Assert.Equal(new Rune(toolName[0]), screen[0, 2].Value);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ToolIconsEnv, previous);
        }
    }

    [Theory]
    [InlineData("mcp__filesystem__read_file")]
    [InlineData("FooBarTool")]
    public void ToolIcons_On_UnknownToolFallsBackToBullet(string toolName)
    {
        var previous = Environment.GetEnvironmentVariable(ToolIconsEnv);
        try
        {
            Environment.SetEnvironmentVariable(ToolIconsEnv, "1");
            using var screen = new Screen(cols: 40, rows: 1);

            MessageRenderer.RenderToolCall(screen, new Rect(0, 0, 40, 1), Theme.Dark, toolName, "summary");

            Assert.Equal("●", RowText.Of(screen, 0, 0, 1));
            Assert.Equal(new Rune(toolName[0]), screen[0, 2].Value);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ToolIconsEnv, previous);
        }
    }

    [Fact]
    public void ToolIcons_On_IconKeepsBulletStyleColor()
    {
        var previous = Environment.GetEnvironmentVariable(ToolIconsEnv);
        try
        {
            Environment.SetEnvironmentVariable(ToolIconsEnv, "1");

            // 未决 = dim 默认前景；完成 = success；错误 = error（颜色口径不变，图标只换形状）。
            using var pending = new Screen(cols: 30, rows: 1);
            MessageRenderer.RenderToolCall(pending, new Rect(0, 0, 30, 1), Theme.Dark, "Read", "x", isActive: true);
            var dim = pending.Styles.GetOrAdd(new TextStyle { Dim = true });
            Assert.Equal(dim, pending[0, 0].StyleId);

            using var success = new Screen(cols: 30, rows: 1);
            MessageRenderer.RenderToolCall(success, new Rect(0, 0, 30, 1), Theme.Dark, "Read", "x");
            var successStyle = success.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Success });
            Assert.Equal(successStyle, success[0, 0].StyleId);

            using var error = new Screen(cols: 30, rows: 1);
            MessageRenderer.RenderToolCall(error, new Rect(0, 0, 30, 1), Theme.Dark, "Bash", "x", hasError: true);
            var errorStyle = error.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Error });
            Assert.Equal(errorStyle, error[0, 0].StyleId);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ToolIconsEnv, previous);
        }
    }

    [Fact]
    public void ToolIcons_On_BlinkOffPhasePrefixIsSpace()
    {
        // 闪烁暗相位（animTimeMs=600）前缀恒空格，图标不亮；布局不跳动，名字仍 col2 起。
        var previous = Environment.GetEnvironmentVariable(ToolIconsEnv);
        try
        {
            Environment.SetEnvironmentVariable(ToolIconsEnv, "1");
            using var screen = new Screen(cols: 30, rows: 1);

            MessageRenderer.RenderToolCall(screen, new Rect(0, 0, 30, 1), Theme.Dark, "Bash", "ls",
                isActive: true, animTimeMs: 600);

            Assert.Equal(" ", RowText.Of(screen, 0, 0, 1));
            Assert.Equal(new Rune('B'), screen[0, 2].Value);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ToolIconsEnv, previous);
        }
    }

    [Fact]
    public void DiffDimmed_Off_UsesLegacyStrongBackground()
    {
        using var screen = new Screen(cols: 40, rows: 2);
        var added = new DiffLine { Kind = DiffLineKind.Added, Content = "new" };
        var removed = new DiffLine { Kind = DiffLineKind.Removed, Content = "old" };
        MessageRenderer.RenderDiffLine(screen, new Rect(0, 0, 40, 1), Theme.Dark, added, 1, 1, null);
        MessageRenderer.RenderDiffLine(screen, new Rect(0, 1, 40, 1), Theme.Dark, removed, 1, 1, null);

        var addedFill = screen.Styles.GetOrAdd(new TextStyle { Background = Theme.Dark.DiffAdded });
        var removedFill = screen.Styles.GetOrAdd(new TextStyle { Background = Theme.Dark.DiffRemoved });
        Assert.Equal(addedFill, screen[0, 39].StyleId);
        Assert.Equal(removedFill, screen[1, 39].StyleId);
    }

    [Fact]
    public void DiffDimmed_On_UsesDimmedTierBackground_KeepsDecorationForeground()
    {
        var previous = Environment.GetEnvironmentVariable(DimmedDiffEnv);
        try
        {
            Environment.SetEnvironmentVariable(DimmedDiffEnv, "1");
            using var screen = new Screen(cols: 40, rows: 2);
            var added = new DiffLine { Kind = DiffLineKind.Added, Content = "new" };
            var removed = new DiffLine { Kind = DiffLineKind.Removed, Content = "old" };
            MessageRenderer.RenderDiffLine(screen, new Rect(0, 0, 40, 1), Theme.Dark, added, 1, 1, null);
            MessageRenderer.RenderDiffLine(screen, new Rect(0, 1, 40, 1), Theme.Dark, removed, 1, 1, null);

            var addedBody = screen.Styles.GetOrAdd(new TextStyle
            {
                Foreground = Theme.Dark.Text,
                Background = Theme.Dark.DiffAddedDimmed,
            });
            var removedBody = screen.Styles.GetOrAdd(new TextStyle
            {
                Foreground = Theme.Dark.Text,
                Background = Theme.Dark.DiffRemovedDimmed,
            });
            var addedGutter = screen.Styles.GetOrAdd(new TextStyle
            {
                Foreground = Theme.Dark.DiffAddedWord,
                Background = Theme.Dark.DiffAddedDimmed,
            });
            var removedGutter = screen.Styles.GetOrAdd(new TextStyle
            {
                Foreground = Theme.Dark.DiffRemovedWord,
                Background = Theme.Dark.DiffRemovedDimmed,
            });

            // 满行底色切弱化档；gutter/marker 装饰前景不变（前景/背景正交叠加）。
            Assert.Equal(addedBody, screen[0, 8].StyleId);
            Assert.Equal(addedGutter, screen[0, 7].StyleId);
            Assert.Equal(removedBody, screen[1, 8].StyleId);
            Assert.Equal(removedGutter, screen[1, 7].StyleId);
        }
        finally
        {
            Environment.SetEnvironmentVariable(DimmedDiffEnv, previous);
        }
    }

    [Fact]
    public void DiffDimmed_ContextRowStaysDimWithoutBackground()
    {
        var previous = Environment.GetEnvironmentVariable(DimmedDiffEnv);
        try
        {
            Environment.SetEnvironmentVariable(DimmedDiffEnv, "1");
            using var screen = new Screen(cols: 40, rows: 1);
            var context = new DiffLine { Kind = DiffLineKind.Context, Content = "keep" };

            MessageRenderer.RenderDiffLine(screen, new Rect(0, 0, 40, 1), Theme.Dark, context, 1, 1, null);

            var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
            Assert.Equal(dim, screen[0, 4].StyleId);
            Assert.Equal(dim, screen[0, 8].StyleId);
        }
        finally
        {
            Environment.SetEnvironmentVariable(DimmedDiffEnv, previous);
        }
    }
}
