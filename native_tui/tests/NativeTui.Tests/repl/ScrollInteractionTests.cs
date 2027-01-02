namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK428 滚动条交互测试（P1-6 — 轨道/滑块命中注册 + 轨道翻页 + 滑块拖拽映射 + hover 高亮 +
/// 不可滚动/窄屏退化不注册命中；滚动条事件不锚选区）。
/// Harness 形态对齐 MouseWiringTests / HitTestWiringTests（FakeReplEngine + 视口模式 80x24 + 选区注入）。
/// </summary>
public sealed class ScrollInteractionTests
{
    private sealed class Harness
    {
        public readonly FakeReplEngine Engine = new();
        public readonly StringWriter Output = new();
        public readonly SelectionState Selection = new(static () => 0);
        public ReplShell Shell = null!;

        public static Harness Create(IReadOnlyList<IScrollItem>? seeds = null, int cols = 80, int rows = 24)
        {
            var harness = new Harness();
            harness.Shell = new ReplShell(
                harness.Engine,
                new BannerItem("1.0.0", "test-model", "按量计费", "/tmp"),
                harness.Output,
                new ReplShellOptions
                {
                    Inline = false,
                    SizeSource = new FakeTerminalSizeSource(cols, rows),
                    SeedMessages = seeds,
                    Selection = harness.Selection,
                });
            harness.Shell.SeedContent();
            return harness;
        }
    }

    /// <summary>鼠标键注入 helper（KeyKind.Mouse + MouseEvent 载荷 — 形态对齐 MouseWiringTests）。</summary>
    private static KeyPress MouseKey(MouseKind kind, MouseButton button, int col, int row) =>
        new(KeyKind.Mouse, string.Empty, Mouse: new MouseEvent(kind, button, col, row, Shift: false, Meta: false, Ctrl: false));

    /// <summary>高内容种子（内容超出视口保证 maxScroll &gt; 0）。</summary>
    private static IReadOnlyList<IScrollItem> TallSeeds(int count) =>
        Enumerable.Range(1, count)
            .Select(static i => (IScrollItem)new AssistantMessageItem($"第 {i} 条消息 — 滚动条交互测试填充内容"))
            .ToList();

    [Fact]
    public void Scrollable_RegistersTrackAndThumbHitRects()
    {
        var harness = Harness.Create(seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var view = harness.Shell.View;

        Assert.True(view.ScrollbarPresent);
        Assert.True(view.ScrollbarTrackRect.Height > 1);
        Assert.True(view.ScrollbarThumbRect.Height >= 1);
        Assert.True(view.ScrollbarThumbRect.Y >= view.ScrollbarTrackRect.Y);
        Assert.True(view.ScrollbarThumbRect.Y + view.ScrollbarThumbRect.Height <= view.ScrollbarTrackRect.Y + view.ScrollbarTrackRect.Height);

        var col = view.ScrollbarTrackRect.X;
        var middleRow = view.ScrollbarTrackRect.Y + view.ScrollbarTrackRect.Height / 2;
        var hitId = view.HitTests.HitTest(middleRow, col);
        Assert.True(hitId is ReplView.ScrollbarTrackHitId or ReplView.ScrollbarThumbHitId);
    }

    [Fact]
    public void PressTrackAboveThumb_PageUp_ScrollsTowardTop()
    {
        var harness = Harness.Create(seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var view = harness.Shell.View;
        var before = view.Messages.ScrollTop;
        Assert.True(before > 0, "前置：内容超出视口（钉底 ScrollTop = MaxScroll）");

        var track = view.ScrollbarTrackRect;
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, track.X, track.Y));

        Assert.True(view.Messages.ScrollTop < before);
        Assert.False(view.Messages.Sticky);
    }

    [Fact]
    public void PressTrackBelowThumb_PageDown_ScrollsTowardBottom()
    {
        var harness = Harness.Create(seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var view = harness.Shell.View;

        // 先上翻一页，让滑块离开底部，轨道下半区可点
        var track = view.ScrollbarTrackRect;
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, track.X, track.Y));
        harness.Shell.RenderAndFlush();
        var afterUp = view.Messages.ScrollTop;
        track = view.ScrollbarTrackRect;

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, track.X, track.Bottom - 1));

        Assert.True(view.Messages.ScrollTop > afterUp);
    }

    [Fact]
    public void DragThumb_MapsScrollPositionTowardTop_DoesNotStartSelection()
    {
        var harness = Harness.Create(seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var view = harness.Shell.View;
        var thumb = view.ScrollbarThumbRect;
        var pressRow = thumb.Y + thumb.Height / 2;

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, thumb.X, pressRow));
        var trackTop = view.ScrollbarTrackRect.Y;
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Drag, MouseButton.Left, thumb.X, trackTop));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Release, MouseButton.Left, thumb.X, trackTop));

        Assert.Equal(0, view.Messages.ScrollTop);
        // 滚动条拖拽不产生文本选区
        Assert.False(harness.Selection.HasSelection);
    }

    [Fact]
    public void MoveOverScrollbar_SetsHovered_MoveAwayClears()
    {
        var harness = Harness.Create(seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var view = harness.Shell.View;
        var track = view.ScrollbarTrackRect;

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Move, MouseButton.Left, track.X, track.Y));
        Assert.True(view.ScrollbarHovered);

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Move, MouseButton.Left, 0, track.Y));
        Assert.False(view.ScrollbarHovered);
    }

    [Fact]
    public void NotScrollable_NoScrollbarPresent_NoHitRegistered()
    {
        var harness = Harness.Create(seeds: TallSeeds(2));
        harness.Shell.RenderAndFlush();
        var view = harness.Shell.View;

        Assert.Equal(0, view.Messages.MaxScroll);
        Assert.False(view.ScrollbarPresent);
        var front = harness.Shell.FrontBuffer;
        Assert.NotNull(front);
        Assert.Null(view.HitTests.HitTest(front.Rows / 2, front.Cols - 1));
    }

    [Fact]
    public void NarrowScreen_NoGutter_NoScrollbarHit()
    {
        var harness = Harness.Create(seeds: TallSeeds(30), cols: 20, rows: 24);
        harness.Shell.RenderAndFlush();
        var view = harness.Shell.View;

        Assert.False(view.ScrollbarPresent);
        var front = harness.Shell.FrontBuffer;
        Assert.NotNull(front);
        Assert.Null(view.HitTests.HitTest(front.Rows / 2, front.Cols - 1));
    }
}
