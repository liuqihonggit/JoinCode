namespace NativeTui.Tests.Repl;

/// <summary>
/// 回底浮动胶囊测试（子项 A — 对齐 Kimi Code 2.1 Jump to bottom）：
/// - 开关默认跟随 TuiParams（ReplView.JumpToBottomPill，yml default 1）；env 覆盖 0 时
///   滚离底部不渲染胶囊文本、不注册命中 rect，渲染与既有纯文本 ScrollAwayHint 路径逐字一致；
/// - 开关开启：滚离底部（sticky=false 且有可滚动历史）时消息区右下末行渲染徽标文案，
///   命中 rect 注册到 HitTests；钉底态不渲染；
/// - 单击胶囊 → 走 MouseController 同一回底通道 ScrollMainToBottom，恢复钉底。
/// 布局形态对齐 MouseWiringTests / HitTestWiringTests 既有 harness 与帧定位写法。
/// </summary>
public sealed class JumpToBottomPillTests
{
    private const int Cols = 60;
    private const int Rows = 12;

    private sealed class Harness
    {
        public ReplShell Shell { get; }

        private Harness(ReplShell shell) => Shell = shell;

        public static Harness Create(IReadOnlyList<IScrollItem>? seeds = null)
        {
            var engine = new FakeReplEngine();
            var output = new StringWriter();
            var selection = new SelectionState(static () => 0);
            var shell = new ReplShell(engine, new BannerItem("1.0.0", "test-model", "按量计费", "/tmp"), output, new ReplShellOptions { Inline = false, SizeSource = new FakeTerminalSizeSource(80, 24), SeedMessages = seeds, Selection = selection });
            shell.SeedContent();
            return new Harness(shell);
        }
    }

    /// <summary>高内容种子（视图滚动测试 — 内容超出视口保证 maxScroll &gt; 0）。</summary>
    private static IReadOnlyList<IScrollItem> TallSeeds(int count) =>
        Enumerable.Range(1, count).Select(static i => (IScrollItem)new AssistantMessageItem($"第 {i} 条消息 — 回底胶囊测试填充内容")).ToList();

    /// <summary>鼠标键注入 helper（形态对齐 MouseWiringTests.MouseKey）。</summary>
    private static KeyPress MouseKey(MouseKind kind, MouseButton button, int col, int row) =>
        new(KeyKind.Mouse, string.Empty, Mouse: new MouseEvent(kind, button, col, row, Shift: false, Meta: false, Ctrl: false));

    private static ReplView TallReplView(int count)
    {
        var view = new ReplView();
        for (var i = 0; i < count; i++)
        {
            view.Messages.Add(new UserMessageItem($"消息{i}"));
        }

        return view;
    }

    private static string ReadRowText(Screen screen, int row) => RowText.Of(screen, row, 0, screen.Cols);

    /// <summary>渲染帧上胶囊文案定位（按屏幕列宽逐格匹配 — 中文宽字符的存储列与字符序号不同，不能直接用字符串 IndexOf）。</summary>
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

        throw new InvalidOperationException("渲染帧上未找到回底胶囊文案（布局变化需核对 ReplView.RenderJumpToBottomPill）");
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

    /// <summary>开关默认跟随 TuiParams（ReplView.JumpToBottomPill，yml default 1；env 可覆盖为 0）。</summary>
    [Fact]
    public void Default_FollowsTuiParamSwitch()
    {
        var view = TallReplView(10);
        Assert.Equal(TuiParams.GetInt("ReplView.JumpToBottomPill") != 0, view.JumpToBottomPill);
    }

    /// <summary>env 覆盖关闭（JCC_TUI_PARAM_REPLVIEW_JUMPTOBOTTOMPILL=0）：滚离底部时无胶囊文本、无胶囊命中 rect。</summary>
    [Fact]
    public void Disabled_ViaEnvOverride_ScrolledAway_NoPillNoHit()
    {
        var previous = Environment.GetEnvironmentVariable(TuiParams.EnvNameOf("ReplView.JumpToBottomPill"));
        try
        {
            Environment.SetEnvironmentVariable(TuiParams.EnvNameOf("ReplView.JumpToBottomPill"), "0");
            using var screen = new Screen(Cols, Rows);
            var view = TallReplView(10);
            view.Messages.ScrollBy(-3);

            view.Render(screen, Theme.Dark);

            Assert.False(view.JumpToBottomPill);
            for (var row = 0; row < Rows; row++)
            {
                Assert.DoesNotContain("回到底部", ReadRowText(screen, row));
            }

            // 消息区右下末行（胶囊预期位置）不命中胶囊 id
            Assert.NotEqual(ReplView.JumpToBottomHitId, view.HitTests.HitTest(Rows - 2, Cols - 2));
        }
        finally
        {
            Environment.SetEnvironmentVariable(TuiParams.EnvNameOf("ReplView.JumpToBottomPill"), previous);
        }
    }

    /// <summary>开关开启 + 滚离底部：消息区右下末行渲染徽标文案，命中 rect 注册胶囊 id。</summary>
    [Fact]
    public void Enabled_ScrolledAway_RendersPillBadgeAndHitRect()
    {
        using var screen = new Screen(Cols, Rows);
        var view = TallReplView(10);
        view.JumpToBottomPill = true;
        view.Messages.ScrollBy(-3);

        view.Render(screen, Theme.Dark);

        var (row, col) = LocatePill(screen);
        Assert.Equal(ReplView.JumpToBottomHitId, view.HitTests.HitTest(row, col));
        // 胶囊末行落在消息区内（不越进输入框/footer 区）
        Assert.True(row < Rows - 4, $"胶囊行 {row} 不应进入输入框区（rows={Rows}）");
    }

    /// <summary>开关开启但钉底（在底部）：不渲染胶囊。</summary>
    [Fact]
    public void Enabled_PinnedAtBottom_NoPill()
    {
        using var screen = new Screen(Cols, Rows);
        var view = TallReplView(10);
        view.JumpToBottomPill = true;

        view.Render(screen, Theme.Dark);

        Assert.True(view.Messages.Sticky);
        for (var row = 0; row < Rows; row++)
        {
            Assert.DoesNotContain("回到底部", ReadRowText(screen, row));
        }

        Assert.NotEqual(ReplView.JumpToBottomHitId, view.HitTests.HitTest(Rows - 2, Cols - 2));
    }

    /// <summary>集成：单击胶囊 → 回到消息区底部并恢复钉底（与 Ctrl+End 热键同一通道）。</summary>
    [Fact]
    public void Enabled_ClickPill_ReturnsToBottom()
    {
        var harness = Harness.Create(seeds: TallSeeds(30));
        harness.Shell.View.JumpToBottomPill = true;
        harness.Shell.RenderAndFlush();
        Assert.True(harness.Shell.View.Messages.Sticky, "前置：初始钉底");

        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        harness.Shell.RenderAndFlush();
        Assert.False(harness.Shell.View.Messages.Sticky, "前置：滚轮上滚已离开底部");

        var frontBuffer = harness.Shell.FrontBuffer;
        Assert.NotNull(frontBuffer);
        var (row, col) = LocatePill(frontBuffer);
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));

        Assert.True(harness.Shell.View.Messages.Sticky);
    }
}
