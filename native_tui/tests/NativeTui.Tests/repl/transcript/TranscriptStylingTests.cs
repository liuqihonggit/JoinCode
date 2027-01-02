namespace NativeTui.Tests.Repl;

/// <summary>
/// transcript 分区着色门禁（TASK175）— 详情页此前是"整屏同色白纸"：工具结果、CoT、错误块与正文
/// 全靠肉眼找前缀，用户反馈"真的分不清"。本组门禁锁三件事：
/// ① 投影按来源挂种类（工具结果／用户／错误／CoT／补丁增删各归其类）；
/// ② 渲染按种类铺满行底色（同一条链上，底色 + 文本样式必须一致，否则块里透黑条）；
/// ③ 搜索命中有可见反馈（反色+粗体），且 CJK 双宽下高亮不串位。
/// 断言用屏幕缓冲的真实单元格样式，不看截图（避免时序错过活动窗口）。
/// </summary>
public sealed class TranscriptStylingTests
{
    [Fact]
    public void ProjectLines_ToolResult_CarriesToolResultKind()
    {
        var lines = TranscriptLines.ProjectLines(new ToolResultItem("ok\nline2")).ToArray();

        Assert.NotEmpty(lines);
        Assert.All(lines, line => Assert.Equal(TranscriptLineKind.ToolResult, line.Kind));
    }

    [Fact]
    public void ProjectLines_ErrorResult_CarriesToolErrorKind()
    {
        var item = new ToolResultItem("boom", null, "boom details\nstack trace", hiddenLines: 0, isError: true);

        var lines = TranscriptLines.ProjectLines(item).ToArray();

        Assert.NotEmpty(lines);
        Assert.All(lines, line => Assert.Equal(TranscriptLineKind.ToolError, line.Kind));
    }

    [Fact]
    public void ProjectLines_UserAndThinking_CarryDistinctKinds()
    {
        var user = TranscriptLines.ProjectLines(new UserMessageItem("hi")).ToArray();
        var assistant = TranscriptLines
            .ProjectLines(new AssistantMessageItem("正文", thinkingContent: "想了想"))
            .ToArray();

        Assert.All(user, line => Assert.Equal(TranscriptLineKind.User, line.Kind));
        Assert.Contains(assistant, line => line.Kind == TranscriptLineKind.Thinking);
        Assert.Contains(assistant, line => line.Kind == TranscriptLineKind.Assistant);
    }

    [Fact]
    public void Render_UserAndToolResultRows_FillDistinctBackgrounds()
    {
        using var screen = new Screen(cols: 40, rows: 6);
        var data = new TranscriptScreenData(
            ["❯ 你好", "  ⎿  结果"],
            0,
            4,
            new TranscriptFooterState(),
            [TranscriptLineKind.User, TranscriptLineKind.ToolResult]);

        TranscriptRenderer.Render(screen, Theme.Dark, data);

        // 行 0 是 ESC 提示，内容行从 row 1 起；TASK422 — 40 列窄屏退化 gutter=1，两侧 gutter 不着色
        var gutter = TuiSpacing.EffectivePageGutterX(screen.Cols);
        Assert.Equal(Color.Default, BackgroundAt(screen, 1, 0));
        Assert.Equal(Theme.Dark.UserMessageBackground, BackgroundAt(screen, 1, gutter));
        Assert.Equal(Theme.Dark.ExpandedBlockBackground, BackgroundAt(screen, 2, gutter));
        // 满行铺底（右缘也要有色 — 否则卡片是"半张"）；右缘 gutter 同样不着色
        Assert.Equal(Theme.Dark.ExpandedBlockBackground, BackgroundAt(screen, 2, screen.Cols - gutter - 1));
        Assert.Equal(Color.Default, BackgroundAt(screen, 2, screen.Cols - 1));
    }

    [Fact]
    public void Render_PromptContext_UsesItsOwnBackgroundDifferentFromToolResult()
    {
        using var screen = new Screen(cols: 20, rows: 6);
        var data = new TranscriptScreenData(
            ["📎 第 1 轮注入", "  ⎿  工具产出"],
            0,
            4,
            new TranscriptFooterState(),
            [TranscriptLineKind.Prompt, TranscriptLineKind.ToolResult]);

        TranscriptRenderer.Render(screen, Theme.Dark, data);

        Assert.Equal(Theme.Dark.PromptContextBackground, BackgroundAt(screen, 1, 0));
        Assert.Equal(Theme.Dark.ExpandedBlockBackground, BackgroundAt(screen, 2, 0));
        // 两档必须真的不同 — 相同就等于整屏一片，用户依旧分不清"注入上下文"和"工具产出"
        Assert.NotEqual(Theme.Dark.PromptContextBackground, Theme.Dark.ExpandedBlockBackground);
        Assert.NotEqual(Theme.Dark.PromptContextBackground, Theme.Dark.UserMessageBackground);
    }

    [Fact]
    public void Render_AssistantRow_HasNoCardBackground()    {
        using var screen = new Screen(cols: 20, rows: 5);
        var data = new TranscriptScreenData(
            ["● 普通正文"],
            0,
            3,
            new TranscriptFooterState(),
            [TranscriptLineKind.Assistant]);

        TranscriptRenderer.Render(screen, Theme.Dark, data);

        Assert.Equal(Color.Default, BackgroundAt(screen, 1, 0));
    }

    [Fact]
    public void Render_DiffRows_UseDiffColors()
    {
        using var screen = new Screen(cols: 30, rows: 6);
        var data = new TranscriptScreenData(
            ["+新增一行", "-删除一行"],
            0,
            4,
            new TranscriptFooterState(),
            [TranscriptLineKind.DiffAdded, TranscriptLineKind.DiffRemoved]);

        TranscriptRenderer.Render(screen, Theme.Dark, data);

        // TASK422 — 30 列 gutter=1，卡片底色从内区左缘铺起
        var gutter = TuiSpacing.EffectivePageGutterX(screen.Cols);
        Assert.Equal(Theme.Dark.DiffAdded, BackgroundAt(screen, 1, gutter));
        Assert.Equal(Theme.Dark.DiffRemoved, BackgroundAt(screen, 2, gutter));
    }

    [Fact]
    public void Render_SearchMatch_InvertsOnlyMatchedSpan()
    {
        using var screen = new Screen(cols: 20, rows: 5);
        var data = new TranscriptScreenData(
            ["0123456789"],
            0,
            3,
            new TranscriptFooterState { SearchQuery = "23", SearchActive = true },
            [TranscriptLineKind.Plain],
            [new TranscriptMatch(0, 2, 2)]);

        TranscriptRenderer.Render(screen, Theme.Dark, data);

        Assert.False(StyleAt(screen, 1, 1).Inverse);
        Assert.True(StyleAt(screen, 1, 2).Inverse);
        Assert.True(StyleAt(screen, 1, 3).Inverse);
        Assert.False(StyleAt(screen, 1, 4).Inverse);
        // 文本不因切写而错位
        Assert.Equal("0123456789", RowText(screen, 1));
    }

    [Fact]
    public void Render_SearchMatch_AfterCjkPrefix_KeepsAlignment()
    {
        using var screen = new Screen(cols: 20, rows: 5);
        // 中文：列号是字符索引（"中文" 占 4 个显示格），高亮必须落在"中文"两字上
        var data = new TranscriptScreenData(
            ["中文abc"],
            0,
            3,
            new TranscriptFooterState { SearchQuery = "中文", SearchActive = true },
            [TranscriptLineKind.Plain],
            [new TranscriptMatch(0, 0, 2)]);

        TranscriptRenderer.Render(screen, Theme.Dark, data);

        Assert.True(StyleAt(screen, 1, 0).Inverse);
        Assert.True(StyleAt(screen, 1, 2).Inverse);
        Assert.False(StyleAt(screen, 1, 4).Inverse);
        Assert.Equal("中文abc", RowText(screen, 1));
    }

    [Fact]
    public void Rewrap_KeepsKindOnEveryWrappedPiece()
    {
        var controller = new TranscriptController(
            () => TranscriptSnapshot.FromLines([new TranscriptLine("这是一段很长很长的工具输出内容", TranscriptLineKind.ToolResult)], 0),
            _ => { })
        { ViewportHeight = 10 };
        controller.Toggle();

        controller.Rewrap(6);

        var snapshot = Assert.IsType<TranscriptSnapshot>(controller.Snapshot);
        Assert.True(snapshot.LineCount > 1, "窄宽度应折出多行");
        for (var index = 0; index < snapshot.LineCount; index++)
        {
            Assert.Equal(TranscriptLineKind.ToolResult, snapshot.KindAt(index));
        }
    }

    private static Color BackgroundAt(Screen screen, int row, int col) =>
        screen.Styles.Get(screen[row, col].StyleId).Background;

    private static TextStyle StyleAt(Screen screen, int row, int col) =>
        screen.Styles.Get(screen[row, col].StyleId);

    private static string RowText(Screen screen, int row)
    {
        var builder = new StringBuilder();
        for (var col = 0; col < screen.Cols; col++)
        {
            // 宽字符占两格，尾部占位格与头部同值 — 跳过否则中文会被读成"中中"
            if (screen[row, col].Width == CellWidth.SpacerTail)
            {
                continue;
            }

            builder.Append(screen[row, col].Value.ToString());
        }

        return builder.ToString().TrimEnd();
    }
}
