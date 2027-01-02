namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK426 — Markdown 排版层级样式映射测试（MapMarkdownStyle）：
/// HeadingScale=1 时 H1/H2/H3/H4+ 的颜色/Bold/Underline/Dim 层级；HeadingScale=0 / Hierarchy=0 全回退旧 flags/样式；
/// 表头 Bold 经 BoldEmphasis 受控；Code→Permission、Link→Suggestion+Underline 既有映射回归；CodeBlock 保持纯文本基调。
/// 环境变量一律 try/finally 还原，避免测试间污染。
/// </summary>
public sealed class TypographyMarkdownTests
{
    /// <summary>在指定 Typography 开关取值下执行动作（try/finally 还原环境变量）。</summary>
    private static void WithTypography(string key, int value, Action action)
    {
        var envName = TuiParams.EnvNameOf(key);
        var previous = Environment.GetEnvironmentVariable(envName);
        Environment.SetEnvironmentVariable(envName, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, previous);
        }
    }

    [Fact]
    public void HeadingScaleEnabled_H1_BrandColorBoldUnderline()
    {
        var style = MessageRenderer.MapMarkdownStyle(
            MarkdownStyle.Bold | MarkdownStyle.Italic | MarkdownStyle.Underline | MarkdownStyle.Heading1, Theme.Dark);

        Assert.True(style.Bold);
        Assert.True(style.Italic);
        Assert.True(style.Underline);
        Assert.False(style.Dim);
        Assert.Equal(Theme.Dark.Claude, style.Foreground);
    }

    [Fact]
    public void HeadingScaleEnabled_H2_SuggestionBold()
    {
        var style = MessageRenderer.MapMarkdownStyle(
            MarkdownStyle.Bold | MarkdownStyle.Heading2, Theme.Dark);

        Assert.True(style.Bold);
        Assert.False(style.Underline);
        Assert.False(style.Dim);
        Assert.Equal(Theme.Dark.Suggestion, style.Foreground);
    }

    [Fact]
    public void HeadingScaleEnabled_H3_BoldOnly()
    {
        var style = MessageRenderer.MapMarkdownStyle(
            MarkdownStyle.Bold | MarkdownStyle.Heading3, Theme.Dark);

        Assert.True(style.Bold);
        Assert.False(style.Underline);
        Assert.False(style.Dim);
        Assert.Equal(default, style.Foreground);
    }

    [Fact]
    public void HeadingScaleEnabled_H4AndBeyond_BoldDim()
    {
        var style = MessageRenderer.MapMarkdownStyle(
            MarkdownStyle.Bold | MarkdownStyle.Heading4, Theme.Dark);

        Assert.True(style.Bold);
        Assert.True(style.Dim);
        Assert.False(style.Underline);
        Assert.Equal(default, style.Foreground);
    }

    [Fact]
    public void HeadingScaleDisabled_HeadingsFallBackToOldStyle()
    {
        // HeadingScale=0：标题分级颜色/修饰不介入，回退旧 h1 三修饰、h2+ 仅 Bold、默认前景。
        WithTypography("Typography.HeadingScale", 0, static () =>
        {
            var h1 = MessageRenderer.MapMarkdownStyle(
                MarkdownStyle.Bold | MarkdownStyle.Italic | MarkdownStyle.Underline | MarkdownStyle.Heading1, Theme.Dark);
            Assert.True(h1.Bold);
            Assert.True(h1.Italic);
            Assert.True(h1.Underline);
            Assert.Equal(default, h1.Foreground);

            var h2 = MessageRenderer.MapMarkdownStyle(
                MarkdownStyle.Bold | MarkdownStyle.Heading2, Theme.Dark);
            Assert.True(h2.Bold);
            Assert.False(h2.Underline);
            Assert.Equal(default, h2.Foreground);
        });
    }

    [Fact]
    public void HierarchyDisabled_AllHeadingEffectsFallback()
    {
        // Hierarchy=0 总开关：标题品牌色/Suggestion 色均不介入，旧修饰与默认前景保留。
        WithTypography("Typography.Hierarchy", 0, static () =>
        {
            var h1 = MessageRenderer.MapMarkdownStyle(
                MarkdownStyle.Bold | MarkdownStyle.Italic | MarkdownStyle.Underline | MarkdownStyle.Heading1, Theme.Dark);
            Assert.True(h1.Bold);
            Assert.True(h1.Italic);
            Assert.True(h1.Underline);
            Assert.Equal(default, h1.Foreground);

            var h2 = MessageRenderer.MapMarkdownStyle(
                MarkdownStyle.Bold | MarkdownStyle.Heading2, Theme.Dark);
            Assert.True(h2.Bold);
            Assert.Equal(default, h2.Foreground);

            var h4 = MessageRenderer.MapMarkdownStyle(
                MarkdownStyle.Bold | MarkdownStyle.Heading4, Theme.Dark);
            Assert.True(h4.Bold);
            Assert.False(h4.Dim);
        });
    }

    [Fact]
    public void DisplayTitlesDisabled_H1KeepsDefaultForeground()
    {
        // DisplayTitles=0：H1 保留 Bold+Underline，前景回落默认色（不伪造字号、不上品牌色）。
        WithTypography("Typography.DisplayTitles", 0, static () =>
        {
            var style = MessageRenderer.MapMarkdownStyle(
                MarkdownStyle.Bold | MarkdownStyle.Underline | MarkdownStyle.Heading1, Theme.Dark);
            Assert.True(style.Bold);
            Assert.True(style.Underline);
            Assert.Equal(default, style.Foreground);
        });
    }

    [Fact]
    public void InlineCode_StillPermissionForeground()
    {
        var style = MessageRenderer.MapMarkdownStyle(MarkdownStyle.Code, Theme.Dark);
        Assert.Equal(Theme.Dark.Permission, style.Foreground);
        Assert.False(style.Bold);
        Assert.False(style.Underline);
    }

    [Fact]
    public void Link_StillSuggestionForegroundUnderline()
    {
        var style = MessageRenderer.MapMarkdownStyle(MarkdownStyle.Link, Theme.Dark);
        Assert.True(style.Underline);
        Assert.Equal(Theme.Dark.Suggestion, style.Foreground);
    }

    [Fact]
    public void TableHeader_StrongWhenBoldEmphasisEnabled()
    {
        var style = MessageRenderer.MapMarkdownStyle(
            MarkdownStyle.Bold | MarkdownStyle.TableHeader, Theme.Dark);
        Assert.True(style.Bold);
        Assert.Equal(default, style.Foreground);
    }

    [Fact]
    public void TableHeader_PlainWhenBoldEmphasisDisabled()
    {
        WithTypography("Typography.BoldEmphasis", 0, static () =>
        {
            var style = MessageRenderer.MapMarkdownStyle(
                MarkdownStyle.Bold | MarkdownStyle.TableHeader, Theme.Dark);
            Assert.False(style.Bold);
            Assert.Equal(default, style.Foreground);
        });
    }

    [Fact]
    public void CodeBlock_MapsToPlainDefaultStyle()
    {
        // 代码块正文：保持旧纯文本基调（语法高亮前景由覆写层保留，此处不引入修饰/颜色）。
        var style = MessageRenderer.MapMarkdownStyle(MarkdownStyle.CodeBlock, Theme.Dark);
        Assert.False(style.Bold);
        Assert.False(style.Italic);
        Assert.False(style.Underline);
        Assert.False(style.Dim);
        Assert.Equal(default, style.Foreground);
    }
}
