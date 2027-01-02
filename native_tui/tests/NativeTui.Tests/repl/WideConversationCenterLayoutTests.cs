namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK419 — 超宽终端主对话列限宽居中（对齐 Codex tui.max_conversation_width）测试：
/// 纯函数分支（宽屏触发居中 / 奇偶余量 / 等宽不触发 / 更窄不触发 / 0 关闭 / 分栏不触发 / 默认 120）+
/// ReplView 直渲染宽屏居中布局（消息区/输入框/footer/建议区/排队面板共用主列矩形）+ 命中坐标随主列平移。
/// </summary>
public sealed class WideConversationCenterLayoutTests
{
    /// <summary>带命中 id 的测试消息项（高 2 行：margin 1 + 正文 1 — 形态对齐 HitTestWiringTests.HitItem）。</summary>
    private sealed record HitItem(string Id, string Text) : IScrollItem
    {
        public int MeasureHeight(int width) => 2;

        public void Render(Screen screen, Rect frame, Theme theme) =>
            screen.WriteText(frame.Y + 1, frame.X, Text, 0, frame.Right);

        public string? HitTestId => Id;
    }

    [Fact]
    public void Resolve_ColumnsExceedMaxWidth_CenteredWithFloorOffset()
    {
        var layout = ConversationColumnLayout.Resolve(160, maxWidth: 120, hasWorkspacePane: false);

        Assert.True(layout.Centered);
        Assert.Equal(20, layout.XOffset);
        Assert.Equal(120, layout.Width);
    }

    [Fact]
    public void Resolve_OddRemainder_FloorPutsExtraColumnOnRight()
    {
        // 159 - 120 = 39，整数除法向下取整 → 左 19、右 20（左侧少 1 列）。
        var layout = ConversationColumnLayout.Resolve(159, maxWidth: 120, hasWorkspacePane: false);

        Assert.True(layout.Centered);
        Assert.Equal(19, layout.XOffset);
        Assert.Equal(120, layout.Width);
    }

    [Fact]
    public void Resolve_ColumnsEqualMaxWidth_NotTriggered_FullWidth()
    {
        var layout = ConversationColumnLayout.Resolve(120, maxWidth: 120, hasWorkspacePane: false);

        Assert.False(layout.Centered);
        Assert.Equal(0, layout.XOffset);
        Assert.Equal(120, layout.Width);
    }

    [Fact]
    public void Resolve_ColumnsNarrowerThanMaxWidth_NotTriggered_FullWidth()
    {
        var layout = ConversationColumnLayout.Resolve(80, maxWidth: 120, hasWorkspacePane: false);

        Assert.False(layout.Centered);
        Assert.Equal(0, layout.XOffset);
        Assert.Equal(80, layout.Width);
    }

    [Fact]
    public void Resolve_MaxWidthZero_Disabled_FullWidth()
    {
        var layout = ConversationColumnLayout.Resolve(160, maxWidth: 0, hasWorkspacePane: false);

        Assert.False(layout.Centered);
        Assert.Equal(0, layout.XOffset);
        Assert.Equal(160, layout.Width);
    }

    [Fact]
    public void Resolve_MaxWidthNegative_TreatedAsDisabled()
    {
        var layout = ConversationColumnLayout.Resolve(160, maxWidth: -1, hasWorkspacePane: false);

        Assert.False(layout.Centered);
        Assert.Equal(160, layout.Width);
    }

    [Fact]
    public void Resolve_WorkspacePaneVisible_NotTriggered_MainColumnAlreadySplit()
    {
        var layout = ConversationColumnLayout.Resolve(160, maxWidth: 120, hasWorkspacePane: true);

        Assert.False(layout.Centered);
        Assert.Equal(0, layout.XOffset);
        Assert.Equal(160, layout.Width);
    }

    [Fact]
    public void DefaultParam_MatchesYamlDefault120()
    {
        Assert.Equal(120, ConversationColumnLayout.MaxConversationWidth);
    }

    [Fact]
    public void Resolve_WithDefaultParam_WideScreenCentered()
    {
        var layout = ConversationColumnLayout.Resolve(160, hasWorkspacePane: false);

        // TASK422：gutter=2 → 内容宽 120-4=116，居中偏移 (160-116)/2=22
        Assert.True(layout.Centered);
        Assert.Equal(22, layout.XOffset);
        Assert.Equal(116, layout.Width);
    }

    [Fact]
    public void MainXOffset_WideScreen_CenteredOffsetAndWidthMatch()
    {
        var view = new ReplView();

        // TASK422：居中主列 22..137（宽 116）
        Assert.Equal(22, view.MainXOffset(160));
        Assert.Equal(116, view.MainWidth(160));
    }

    [Fact]
    public void MainXOffset_NarrowAndBoundary_OffsetZero_FullWidth()
    {
        var view = new ReplView();

        // TASK422：未触发居中时主列 = 终端宽扣左右 gutter（80→2/76；120→2/116，无居中偏移裁剪）
        Assert.Equal(2, view.MainXOffset(80));
        Assert.Equal(76, view.MainWidth(80));
        Assert.Equal(2, view.MainXOffset(120));
        Assert.Equal(116, view.MainWidth(120));
    }

    /// <summary>宽屏居中：消息行/输入框/footer 全部落在 [20, 140) 主列内，两侧留白。</summary>
    [Fact]
    public void Render_WideScreen_MainColumnCentered_AndHitRectsFollow()
    {
        using var screen = new Screen(cols: 160, rows: 10);
        var view = new ReplView
        {
            Input = "hi",
            CursorCol = 2,
            Footer = new FooterState { Mode = PermissionMode.Ask },
        };
        view.Messages.Add(new HitItem("msg:1", "hello world"));
        view.Render(screen, Theme.Dark);

        // TASK422（gutter=2 + InputGapY=1 + InputPaddingX=1）：主列 [22, 138) 宽 116；
        // 垂直：footer 行 9 / 间隔 8 / 输入框 5-7（顶边线 5 / 文本 6 / 底边线 7）— 消息区 0-4，正文行 1。
        // 顶边线：两侧各 22 列留白，主列内 116 列纯 ─。
        Assert.Equal(new string(' ', 22), RowText.Of(screen, 5, 0, 22));
        Assert.Equal(new string('─', 116), RowText.Of(screen, 5, 22, 116));
        Assert.Equal(new string(' ', 22), RowText.Of(screen, 5, 138, 22));
        // 输入文本行 6：❯ 自主列左缘 22 + 内部 padding 1 = 列 23 起。
        Assert.Equal("❯ hi", RowText.Of(screen, 6, 23, 5).TrimEnd());
        // 消息行 1：正文自主列左缘 22 起（HitItem 纯文本，无用户消息前缀）。
        Assert.Equal("hello world", RowText.Of(screen, 1, 22, 12).TrimEnd());
        // footer：起始列 22（gutter=2 时与旧全出血页脚的左锚点一致），占主列宽 116。
        Assert.StartsWith("⏵⏵ 询问模式 已开启", RowText.Of(screen, 9, 22, 116).TrimEnd());

        // 命中坐标随主列平移：注册矩形 X=22、Width=116；列 21 / 138 落在主列外不命中。
        Assert.Equal("msg:1", view.HitTests.HitTest(row: 1, col: 22));
        Assert.Equal("msg:1", view.HitTests.HitTest(row: 1, col: 137));
        Assert.Null(view.HitTests.HitTest(row: 1, col: 21));
        Assert.Null(view.HitTests.HitTest(row: 1, col: 138));
        var (item, frame) = view.Messages.LastRenderedFrames[0];
        Assert.Equal("msg:1", item.HitTestId);
        Assert.Equal(22, frame.X);
        Assert.Equal(116, frame.Width);
    }

    /// <summary>未触发（80 列 &le; 120）：布局与旧全宽逐字节一致 — 边框满宽、内容贴左缘 0。</summary>
    [Fact]
    public void Render_NarrowScreen_LayoutUnchanged_FullWidth()
    {
        using var screen = new Screen(cols: 80, rows: 10);
        var view = new ReplView { Input = "hi", CursorCol = 2, Footer = new FooterState { Mode = PermissionMode.Ask } };
        view.Messages.Add(new UserMessageItem("hello world"));
        view.Render(screen, Theme.Dark);

        // TASK422（cols=80 gutter=2，内区列 2..77 宽 76）：不触发居中，主列扣左右留白；输入框行 5-7，消息正文行 1。
        Assert.Equal(new string('─', 76), RowText.Of(screen, 5, 2, 76));
        Assert.Equal("❯ hi", RowText.Of(screen, 6, 3, 5).TrimEnd());
        Assert.Equal("❯ hello world", RowText.Of(screen, 1, 2, 14).TrimEnd());
    }

    /// <summary>边界：columns == 限宽 120 不触发，主列仍满宽 120。</summary>
    [Fact]
    public void Render_AtBoundaryWidth120_NotTriggered_FullWidth()
    {
        using var screen = new Screen(cols: 120, rows: 10);
        var view = new ReplView { Input = "hi", CursorCol = 2, Footer = new FooterState { Mode = PermissionMode.Ask } };
        view.Messages.Add(new UserMessageItem("hello world"));
        view.Render(screen, Theme.Dark);

        // TASK422（cols=120 边界不触发居中，主列 = 120 - 2*2 = 116，列 2..117）：输入框行 5-7，消息正文行 1。
        Assert.Equal(new string('─', 116), RowText.Of(screen, 5, 2, 116));
        Assert.Equal("❯ hello world", RowText.Of(screen, 1, 2, 14).TrimEnd());
    }

    /// <summary>建议区与排队面板同样收敛到主列：文本自主列左缘 20 起，不越入两侧留白。</summary>
    [Fact]
    public void Render_WideScreen_SuggestionsAndQueueStayInColumn()
    {
        using var screen = new Screen(cols: 160, rows: 12);
        var view = new ReplView
        {
            Input = "/he",
            CursorCol = 3,
            Footer = new FooterState { Mode = PermissionMode.Auto },
            Suggestions =
            [
                new CommandSuggestion("help", "显示帮助", [], IsHidden: false),
                new CommandSuggestion("hello", "问候", [], IsHidden: false),
            ],
            SuggestionIndex = 0,
            SuggestionNameColumnWidth = 11,
            QueuedInputs = ["待发送一条"],
        };
        view.Render(screen, Theme.Dark);

        // TASK422（主列 [22,138) 宽 116；SuggestionPaddingX/Y=1；InputGapY=1）：
        // 排队面板贴输入框上方（输入区行 2-4 → 排队行 1）；建议区在输入框下方前留白行 5、padding 行 6 与 9、内容行 7-8、后留白行 10；footer 行 11。
        // 建议内容自列 22 + SuggestionPaddingX 1 = 23 起（图标 + 空格，名称从 25 起）；建议行 9/10 → 7/8。
        Assert.Equal("⌘ /help", RowText.Of(screen, 7, 23, 7).TrimEnd());
        Assert.Equal("⌘ /hello", RowText.Of(screen, 8, 23, 8).TrimEnd());
        // 排队行自列 22 起（紧随主列左缘）。
        Assert.Equal($"{Figures.Pointer} 待发送一条", RowText.Of(screen, 1, 22, 14).TrimEnd());
        // 主列外两侧留白：行 7 列 21 / 138 为空白。
        Assert.Equal(Cell.Blank, screen[7, 21]);
        Assert.Equal(Cell.Blank, screen[7, 138]);
    }
}
