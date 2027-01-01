namespace NativeTui.Tests.Markdown;

/// <summary>
/// TASK418 — 布局层前缀渲染：任务列表 ☐/☑/▶ 三态前缀与开关关闭回退；CoT 简易解析器删除线开关。
/// </summary>
public sealed class TaskListStrikethrough418Tests
{
    /// <summary>构造文本段。</summary>
    private static MarkdownSegment Seg(string text, MarkdownStyle style = MarkdownStyle.None) => new(text, style);

    /// <summary>在指定开关取值下执行动作（try/finally 还原环境变量，避免测试间污染）。</summary>
    private static void WithSwitch(string key, bool enabled, Action action)
    {
        var envName = TuiParams.EnvNameOf(key);
        var previous = Environment.GetEnvironmentVariable(envName);
        Environment.SetEnvironmentVariable(envName, enabled ? "1" : "0");
        try
        {
            action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, previous);
        }
    }

    /// <summary>构造仅含一个无序列表的文档。</summary>
    private static MarkdownDocument DocWithItems(params MarkdownListItem[] items) =>
        new(new[] { new MarkdownList(false, 1, items) });

    [Fact]
    public void Layout_UncheckedItem_RendersUncheckedBoxPrefix()
    {
        var doc = DocWithItems(new MarkdownListItem([new MarkdownParagraph([Seg("a")])], false));

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(["☐ a"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_CheckedItem_RendersCheckedBoxPrefix()
    {
        var doc = DocWithItems(new MarkdownListItem([new MarkdownParagraph([Seg("b")])], true));

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(["☑ b"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_InProgressItem_RendersTrianglePrefix()
    {
        var doc = DocWithItems(new MarkdownListItem([new MarkdownParagraph([Seg("c")])], null, true));

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(["▶ c"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_PlainItem_RendersDashPrefix()
    {
        var doc = DocWithItems(new MarkdownListItem([new MarkdownParagraph([Seg("d")])]));

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(["- d"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_CheckboxSwitchOff_FallsBackToDashPrefix()
    {
        WithSwitch("Markdown.TaskListCheckboxes", false, static () =>
        {
            var doc = DocWithItems(
                new MarkdownListItem([new MarkdownParagraph([Seg("a")])], false),
                new MarkdownListItem([new MarkdownParagraph([Seg("b")])], true),
                new MarkdownListItem([new MarkdownParagraph([Seg("c")])], null, true),
                new MarkdownListItem([new MarkdownParagraph([Seg("d")])]));

            var lines = MarkdownLayout.Layout(doc, width: 80);

            Assert.Equal(["- a", "- b", "- c", "- d"], lines.Select(PlainText));
        });
    }

    [Fact]
    public void Layout_NestedCheckedItem_InnerKeepsBoxPrefixOuterDash()
    {
        var doc = new MarkdownDocument([new MarkdownList(false, 1,
        [
            new MarkdownListItem(
            [
                new MarkdownParagraph([Seg("outer")]),
                new MarkdownList(false, 1, [new MarkdownListItem([new MarkdownParagraph([Seg("nested")])], true)]),
            ]),
        ])]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(["- outer", "  ☑ nested"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_OrderedCheckedItem_KeepsOrderedNumberPrefix()
    {
        var doc = new MarkdownDocument([new MarkdownList(true, 1,
        [
            new MarkdownListItem([new MarkdownParagraph([Seg("ordered")])], true),
        ])]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(["1. ordered"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_StrikethroughSegment_KeepsTextAndFlag()
    {
        var doc = new MarkdownDocument([new MarkdownParagraph([Seg("x", MarkdownStyle.Strikethrough)])]);

        var line = Assert.Single(MarkdownLayout.Layout(doc, width: 80));

        Assert.Equal("x", PlainText(line));
        Assert.Equal(MarkdownStyle.Strikethrough, line[0].Style);
    }

    [Fact]
    public void Parser_StrikethroughDoubleTilde_ProducesStrikeSegment()
    {
        var segments = InlineMarkdownParser.ParseLine("a ~~gone~~ b");

        Assert.Equal(3, segments.Count);
        Assert.Equal("gone", segments[1].Text);
        Assert.Equal(MarkdownStyle.Strikethrough, segments[1].Style);
    }

    [Fact]
    public void Parser_StrikethroughOffSwitch_DegradesToPlain()
    {
        WithSwitch("Markdown.Strikethrough", false, static () =>
        {
            Assert.Empty(InlineMarkdownParser.ParseLine("~~gone~~"));
        });
    }

    /// <summary>拼接一行全部段的纯文本。</summary>
    private static string PlainText(IReadOnlyList<MarkdownSegment> line) =>
        string.Concat(line.Select(static segment => segment.Text));
}
