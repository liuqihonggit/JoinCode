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

        Assert.True(layout.Centered);
        Assert.Equal(20, layout.XOffset);
        Assert.Equal(120, layout.Width);
    }

    [Fact]
    public void MainXOffset_WideScreen_CenteredOffsetAndWidthMatch()
    {
        var view = new ReplView();

        Assert.Equal(20, view.MainXOffset(160));
        Assert.Equal(120, view.MainWidth(160));
    }

    [Fact]
    public void MainXOffset_NarrowAndBoundary_OffsetZero_FullWidth()
    {
        var view = new ReplView();

        Assert.Equal(0, view.MainXOffset(80));
        Assert.Equal(80, view.MainWidth(80));
        Assert.Equal(0, view.MainXOffset(120));
        Assert.Equal(120, view.MainWidth(120));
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

        // 垂直布局与 ReplViewTests 一致：footer 行 9 / 底边线 8 / 文本 7 / 顶边线 6 / 间隔 5 / 消息 1。
        // 顶边线：两侧各 20 列留白，主列内 120 列纯 ─。
        Assert.Equal(new string(' ', 20), RowText.Of(screen, 6, 0, 20));
        Assert.Equal(new string('─', 120), RowText.Of(screen, 6, 20, 120));
        Assert.Equal(new string(' ', 20), RowText.Of(screen, 6, 140, 20));
        // 输入文本行：提示符自主列左缘 20 起。
        Assert.Equal("❯ hi", RowText.Of(screen, 7, 20, 5).TrimEnd());
        // 消息行：正文自主列左缘 20 起（HitItem 纯文本，无用户消息前缀）。
        Assert.Equal("hello world", RowText.Of(screen, 1, 20, 12).TrimEnd());
        // footer：paddingX=2 相对主列左缘 → 起始列 22。
        Assert.StartsWith("⏵⏵ 询问模式 已开启", RowText.Of(screen, 9, 22, 118).TrimEnd());

        // 命中坐标随主列平移：注册矩形 X=20、Width=120；列 19 / 140 落在主列外不命中。
        Assert.Equal("msg:1", view.HitTests.HitTest(row: 1, col: 20));
        Assert.Equal("msg:1", view.HitTests.HitTest(row: 1, col: 139));
        Assert.Null(view.HitTests.HitTest(row: 1, col: 19));
        Assert.Null(view.HitTests.HitTest(row: 1, col: 140));
        var (item, frame) = view.Messages.LastRenderedFrames[0];
        Assert.Equal("msg:1", item.HitTestId);
        Assert.Equal(20, frame.X);
        Assert.Equal(120, frame.Width);
    }

    /// <summary>未触发（80 列 &le; 120）：布局与旧全宽逐字节一致 — 边框满宽、内容贴左缘 0。</summary>
    [Fact]
    public void Render_NarrowScreen_LayoutUnchanged_FullWidth()
    {
        using var screen = new Screen(cols: 80, rows: 10);
        var view = new ReplView { Input = "hi", CursorCol = 2, Footer = new FooterState { Mode = PermissionMode.Ask } };
        view.Messages.Add(new UserMessageItem("hello world"));
        view.Render(screen, Theme.Dark);

        Assert.Equal(new string('─', 80), RowText.Of(screen, 6, 0, 80));
        Assert.Equal("❯ hi", RowText.Of(screen, 7, 0, 5).TrimEnd());
        Assert.Equal("❯ hello world", RowText.Of(screen, 1, 0, 14).TrimEnd());
    }

    /// <summary>边界：columns == 限宽 120 不触发，主列仍满宽 120。</summary>
    [Fact]
    public void Render_AtBoundaryWidth120_NotTriggered_FullWidth()
    {
        using var screen = new Screen(cols: 120, rows: 10);
        var view = new ReplView { Input = "hi", CursorCol = 2, Footer = new FooterState { Mode = PermissionMode.Ask } };
        view.Messages.Add(new UserMessageItem("hello world"));
        view.Render(screen, Theme.Dark);

        Assert.Equal(new string('─', 120), RowText.Of(screen, 6, 0, 120));
        Assert.Equal("❯ hello world", RowText.Of(screen, 1, 0, 14).TrimEnd());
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

        // 建议行（行 9-10）与排队行（输入框上方）自主列左缘 20 起；建议行带 TASK418 类型图标列（图标 + 空格，名称起 22）。
        Assert.Equal("⌘ /help", RowText.Of(screen, 9, 20, 7).TrimEnd());
        Assert.Equal("⌘ /hello", RowText.Of(screen, 10, 20, 8).TrimEnd());
        // 排队面板贴输入框上方：输入区 3 行（底边线 8 / 文本 7 / 顶边线 6），排队行 5。
        Assert.Equal($"{Figures.Pointer} 待发送一条", RowText.Of(screen, 5, 20, 14).TrimEnd());
        // 主列外两侧留白：行 9 列 19 / 140 为空白。
        Assert.Equal(Cell.Blank, screen[9, 19]);
        Assert.Equal(Cell.Blank, screen[9, 140]);
    }
}
