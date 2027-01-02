namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK428 — 键盘翻页历史测试：
/// inline 实时视图下空/单行输入 PageUp/PageDown 可直接滚动消息历史（进入/退出浏览态）；
/// 多行输入不误滚动（保持既有输入行首/行尾语义）；Shift+PageUp/PageDown 始终可滚动；
/// 无历史无副作用；全屏视口与 Ctrl+Home/Ctrl+End 既有行为不回归。
/// Harness 形态对齐 MouseWiringTests（FakeReplEngine + FakeTerminalSizeSource + StringWriter）。
/// </summary>
public sealed class ScrollKeyboardTests
{
    private sealed class Harness
    {
        public required FakeReplEngine Engine { get; init; }
        public required StringWriter Output { get; init; }
        public required SelectionState Selection { get; init; }
        public required ReplShell Shell { get; init; }

        public static Harness Create(bool inline = true, IReadOnlyList<IScrollItem>? seeds = null)
        {
            var engine = new FakeReplEngine();
            var output = new StringWriter();
            var selection = new SelectionState(static () => 0);
            var shell = new ReplShell(
                engine,
                new BannerItem("1.0.0", "test-model", "按量计费", "/tmp"),
                output,
                new ReplShellOptions
                {
                    Inline = inline,
                    SizeSource = new FakeTerminalSizeSource(80, 24),
                    SeedMessages = seeds,
                    Selection = selection,
                });
            shell.SeedContent();
            return new Harness { Engine = engine, Output = output, Selection = selection, Shell = shell };
        }
    }

    /// <summary>高内容种子（viewport 滚动测试 — 内容超出 24 行视口保证 maxScroll &gt; 0）。</summary>
    private static IReadOnlyList<IScrollItem> TallSeeds(int count) =>
        Enumerable.Range(1, count).Select(static i => (IScrollItem)new AssistantMessageItem($"第 {i} 条消息 — 键盘翻页测试填充内容")).ToList();

    [Fact]
    public void EmptyInput_InlineRealtime_PageUpEntersBrowseAndScrollsUp()
    {
        var harness = Harness.Create(inline: true, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        Assert.True(harness.Shell.View.Messages.Sticky);

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.PageUp));
        harness.Shell.RenderAndFlush();

        Assert.False(harness.Shell.View.Messages.Sticky);
        Assert.True(harness.Shell.View.Messages.MaxScroll > 0);
        Assert.True(harness.Shell.View.Messages.ScrollTop < harness.Shell.View.Messages.MaxScroll, "PageUp 应上翻进入浏览态");
    }

    [Fact]
    public void EmptyInput_InlineRealtime_PageDownScrollsBackTowardBottom()
    {
        var harness = Harness.Create(inline: true, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.PageUp));
        harness.Shell.RenderAndFlush();
        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.PageUp));
        harness.Shell.RenderAndFlush();
        var afterUp = harness.Shell.View.Messages.ScrollTop;
        Assert.True(afterUp < harness.Shell.View.Messages.MaxScroll);

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.PageDown));
        harness.Shell.RenderAndFlush();

        Assert.True(harness.Shell.View.Messages.ScrollTop > afterUp, "PageDown 应在浏览态内下翻");
    }

    [Fact]
    public void MultilineInput_PageUp_DoesNotScroll_KeepsCursorAtLineStart()
    {
        var harness = Harness.Create(inline: true, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var before = harness.Shell.View.Messages.ScrollTop;

        harness.Shell.Input.Replace("第一行\n第二行", cursorToStart: false);
        harness.Shell.RenderAndFlush();
        before = harness.Shell.View.Messages.ScrollTop;
        // 光标在第二行尾；PageUp 归当前逻辑行行首（既有编辑语义保留 — 未被滚动链路吞掉）
        Assert.Equal(7, harness.Shell.Input.CursorCol);

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.PageUp));
        harness.Shell.RenderAndFlush();

        // 多行输入 PageUp 未被滚动链路吞掉：仍钉底不进入浏览态（保持输入行首语义）
        Assert.True(harness.Shell.View.Messages.Sticky);
        Assert.Equal(4, harness.Shell.Input.CursorCol);
    }

    [Fact]
    public void MultilineInput_ShiftPageUp_StillScrollsHistory()
    {
        var harness = Harness.Create(inline: true, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var before = harness.Shell.View.Messages.ScrollTop;

        harness.Shell.Input.Replace("第一行\n第二行", cursorToStart: false);
        harness.Shell.RenderAndFlush();
        before = harness.Shell.View.Messages.ScrollTop;

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.PageUp, shift: true));
        harness.Shell.RenderAndFlush();

        Assert.False(harness.Shell.View.Messages.Sticky);
        Assert.True(harness.Shell.View.Messages.ScrollTop < harness.Shell.View.Messages.MaxScroll, "Shift+PageUp 多行输入下仍应上翻");
    }

    [Fact]
    public void NoHistory_PageUp_NoSideEffect()
    {
        var harness = Harness.Create(inline: true, seeds: [new AssistantMessageItem("仅一条消息")]);
        harness.Shell.RenderAndFlush();

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.PageUp));
        harness.Shell.RenderAndFlush();

        Assert.Equal(0, harness.Shell.View.Messages.ScrollTop);
        Assert.True(harness.Shell.View.Messages.Sticky);
    }

    [Fact]
    public void FullscreenMode_PageUpPageDown_NoRegression()
    {
        var harness = Harness.Create(inline: false, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();
        var before = harness.Shell.View.Messages.ScrollTop;
        Assert.True(before > 0);

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.PageUp));
        harness.Shell.RenderAndFlush();
        var afterUp = harness.Shell.View.Messages.ScrollTop;
        Assert.True(afterUp < before);

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.PageDown));
        harness.Shell.RenderAndFlush();
        Assert.True(harness.Shell.View.Messages.ScrollTop > afterUp);
    }

    [Fact]
    public void CtrlHome_CtrlEnd_Preserved()
    {
        var harness = Harness.Create(inline: false, seeds: TallSeeds(30));
        harness.Shell.RenderAndFlush();

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.Home, ctrl: true));
        harness.Shell.RenderAndFlush();
        Assert.Equal(0, harness.Shell.View.Messages.ScrollTop);

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.End, ctrl: true));
        harness.Shell.RenderAndFlush();
        Assert.True(harness.Shell.View.Messages.Sticky);
        Assert.Equal(harness.Shell.View.Messages.MaxScroll, harness.Shell.View.Messages.ScrollTop);
    }
}
