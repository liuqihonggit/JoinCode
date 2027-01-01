namespace NativeTui.Markdown.Tests;

/// <summary>
/// TASK418 — Markdown 投影器侧：删除线 ~~text~~ 开关接通/关分支，任务列表三态（未勾选/已勾选/进行中）投影。
/// </summary>
public sealed class TaskListStrikethrough418Tests
{
    /// <summary>投影并取首个块。</summary>
    private static MarkdownBlock FirstBlock(string markdown)
    {
        var block = MarkdigProjector.Project(markdown).Blocks.FirstOrDefault();
        Assert.NotNull(block);
        return block;
    }

    /// <summary>取块内唯一段落的段列表。</summary>
    private static IReadOnlyList<MarkdownSegment> InlineOf(MarkdownBlock block) =>
        Assert.IsType<MarkdownParagraph>(block).Segments;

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

    [Fact]
    public void Project_StrikethroughDoubleTilde_ProjectsStrikethroughFlag()
    {
        var segments = InlineOf(FirstBlock("~~gone~~"));

        var segment = Assert.Single(segments);
        Assert.Equal("gone", segment.Text);
        Assert.Equal(MarkdownStyle.Strikethrough, segment.Style);
    }

    [Fact]
    public void Project_StrikethroughOffSwitch_IgnoresTildeLikeBaseline()
    {
        WithSwitch("Markdown.Strikethrough", false, static () =>
        {
            var segments = InlineOf(FirstBlock("~~gone~~"));

            var segment = Assert.Single(segments);
            Assert.Equal("gone", segment.Text);
            Assert.Equal(MarkdownStyle.None, segment.Style);
        });
    }

    [Fact]
    public void Project_TaskListUnchecked_CheckedFalse()
    {
        var list = Assert.IsType<MarkdownList>(FirstBlock("- [ ] a"));

        var item = Assert.Single(list.Items);
        Assert.Equal(false, item.Checked);
        Assert.False(item.InProgress);
        Assert.Equal("a", PlainText(Assert.IsType<MarkdownParagraph>(Assert.Single(item.Children)).Segments));
    }

    [Fact]
    public void Project_TaskListCheckedLowerX_CheckedTrue()
    {
        var list = Assert.IsType<MarkdownList>(FirstBlock("- [x] b"));

        var item = Assert.Single(list.Items);
        Assert.Equal(true, item.Checked);
        Assert.False(item.InProgress);
    }

    [Fact]
    public void Project_TaskListCheckedUpperX_CheckedTrue()
    {
        var list = Assert.IsType<MarkdownList>(FirstBlock("- [X] c"));

        var item = Assert.Single(list.Items);
        Assert.Equal(true, item.Checked);
        Assert.False(item.InProgress);
    }

    [Fact]
    public void Project_TaskListInProgressGt_InProgressTrueAndMarkerStripped()
    {
        var list = Assert.IsType<MarkdownList>(FirstBlock("- [>] d"));

        var item = Assert.Single(list.Items);
        Assert.Null(item.Checked);
        Assert.True(item.InProgress);
        Assert.Equal("d", PlainText(Assert.IsType<MarkdownParagraph>(Assert.Single(item.Children)).Segments));
    }

    [Fact]
    public void Project_TaskListInProgressTilde_InProgressTrueAndMarkerStripped()
    {
        var list = Assert.IsType<MarkdownList>(FirstBlock("- [~] e"));

        var item = Assert.Single(list.Items);
        Assert.Null(item.Checked);
        Assert.True(item.InProgress);
        Assert.Equal("e", PlainText(Assert.IsType<MarkdownParagraph>(Assert.Single(item.Children)).Segments));
    }

    [Fact]
    public void Project_PlainListItem_HasNoTaskState()
    {
        var list = Assert.IsType<MarkdownList>(FirstBlock("- d"));

        var item = Assert.Single(list.Items);
        Assert.Null(item.Checked);
        Assert.False(item.InProgress);
    }

    [Fact]
    public void Project_NestedTaskList_InnerKeepsCheckedOuterPlain()
    {
        var list = Assert.IsType<MarkdownList>(FirstBlock("- outer\n  - [x] nested"));

        var outer = list.Items[0];
        Assert.Null(outer.Checked);
        var nested = Assert.IsType<MarkdownList>(outer.Children[1]);
        Assert.Equal(true, Assert.Single(nested.Items).Checked);
    }

    [Fact]
    public void Project_OrderedTaskList_CarriesCheckedState()
    {
        var list = Assert.IsType<MarkdownList>(FirstBlock("1. [x] ordered"));

        Assert.True(list.Ordered);
        Assert.Equal(true, Assert.Single(list.Items).Checked);
    }

    [Fact]
    public void Project_StrikethroughInsideLink_KeepsLinkAndStrikethroughFlags()
    {
        var segments = InlineOf(FirstBlock("[~~t~~](http://x)"));

        var segment = Assert.Single(segments);
        Assert.Equal("t", segment.Text);
        Assert.True(segment.Style.HasFlag(MarkdownStyle.Link));
        Assert.True(segment.Style.HasFlag(MarkdownStyle.Strikethrough));
        Assert.Equal("http://x", segment.Url);
    }

    [Fact]
    public void Project_CodeSpan_IsolatesTildesFromEmphasis()
    {
        var segments = InlineOf(FirstBlock("`~~not~~`"));

        var segment = Assert.Single(segments);
        Assert.Equal("~~not~~", segment.Text);
        Assert.Equal(MarkdownStyle.Code, segment.Style);
    }

    /// <summary>拼接段列表纯文本。</summary>
    private static string PlainText(IReadOnlyList<MarkdownSegment> segments) =>
        string.Concat(segments.Select(static segment => segment.Text));
}
