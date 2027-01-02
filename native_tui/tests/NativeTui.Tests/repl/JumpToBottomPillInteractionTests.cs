namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK428 回底胶囊与滚动条联动测试（P1-6）：胶囊仅在滚离底部且有可滚动历史时显示，
/// 回到底部后下一帧自动隐藏；单击胶囊走既有 ScrollMainToBottom 通道恢复钉底。
/// Harness 形态对齐 JumpToBottomPillTests / MouseWiringTests。
/// </summary>
public sealed class JumpToBottomPillInteractionTests
{
    private sealed class Harness
    {
        public ReplShell Shell { get; }

        private Harness(ReplShell shell) => Shell = shell;

        public static Harness Create(IReadOnlyList<IScrollItem>? seeds = null)
        {
            var engine = new FakeReplEngine();
            var output = new StringWriter();
            var shell = new ReplShell(
                engine,
                new BannerItem("1.0.0", "test-model", "按量计费", "/tmp"),
                output,
                new ReplShellOptions
                {
                    Inline = false,
                    SizeSource = new FakeTerminalSizeSource(80, 24),
                    SeedMessages = seeds,
                    Selection = new SelectionState(static () => 0),
                });
            shell.SeedContent();
            return new Harness(shell);
        }
    }

    private static KeyPress MouseKey(MouseKind kind, MouseButton button, int col, int row) =>
        new(KeyKind.Mouse, string.Empty, Mouse: new MouseEvent(kind, button, col, row, Shift: false, Meta: false, Ctrl: false));

    private static IReadOnlyList<IScrollItem> TallSeeds(int count) =>
        Enumerable.Range(1, count)
            .Select(static i => (IScrollItem)new AssistantMessageItem($"第 {i} 条消息 — 回底胶囊联动测试填充内容"))
            .ToList();

    private static (int Row, int Col) LocatePill(Screen screen)
    {
        for (var row = 0; row < screen.Rows; row++)
        {
            for (var col = 0; col < screen.Cols; col++)
            {
                if (MatchAt(screen, row, col, "回到底部"))
                {
                    return (row, col);
                }
            }
        }

        throw new InvalidOperationException("渲染帧上未找到回底胶囊文案");
    }

    private static bool MatchAt(Screen screen, int row, int startCol, string text)
    {
        var col = startCol;
        foreach (var ch in text)
        {
            while (col < screen.Cols && screen[row, col].Width == CellWidth.SpacerTail)
            {
                col++;
            }

            if (col >= screen.Cols || screen[row, col].Value.ToString() != ch.ToString())
            {
                return false;
            }

            col++;
        }

        return true;
    }

    [Fact]
    public void ClickPill_ReturnsToBottom_PillHidesOnNextFrame()
    {
        var harness = Harness.Create(seeds: TallSeeds(30));
        harness.Shell.View.JumpToBottomPill = true;
        harness.Shell.RenderAndFlush();
        Assert.True(harness.Shell.View.Messages.Sticky);

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        harness.Shell.RenderAndFlush();
        Assert.False(harness.Shell.View.Messages.Sticky);

        var front = harness.Shell.FrontBuffer;
        Assert.NotNull(front);
        var (row, col) = LocatePill(front);

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
        Assert.True(harness.Shell.View.Messages.Sticky);

        // 回到底部后下一帧胶囊自动隐藏（与滚动条联动：钉底态无离底历史不渲染胶囊）
        harness.Shell.RenderAndFlush();
        var refreshed = harness.Shell.FrontBuffer;
        Assert.NotNull(refreshed);
        for (var r = 0; r < refreshed.Rows; r++)
        {
            Assert.DoesNotContain("回到底部", RowText.Of(refreshed, r, 0, refreshed.Cols));
        }
    }
}
