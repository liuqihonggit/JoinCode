namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK428 退出浏览 / 回底 / 高度变化路径 scrollback 保留门禁（集成层）：
/// 滚轮回底、点回底胶囊、Ctrl+End、浏览态打字、Shift+Tab 等退出路径均不得输出
/// EraseSavedLines（ESC[3J）—— 旧策略 ExitInlineBrowse 置 ForceFullReset，BlankPrev 跨尺寸
/// FullReset 会连用户终端既有历史一并清掉；新策略软重锚定只清可见区 + 归位整帧重绘。
/// 序列级断言：退出帧输出不得含 ESC[3J；不依赖内部帧状态猜测。
/// </summary>
public sealed class InlineScrollbackPreservationTests
{
    private const int Cols = 80;
    private const int Rows = 24;

    private sealed class Harness
    {
        public readonly FakeReplEngine Engine = new();
        public readonly StringWriter Output = new();
        public readonly FakeTerminalSizeSource Size = new(Cols, Rows);
        public readonly ReplShell Shell;

        private Harness(IReadOnlyList<IScrollItem>? seeds)
        {
            Shell = new ReplShell(Engine, new BannerItem("1.0.0", "test-model", "按量计费", "/tmp"),
                Output, new ReplShellOptions { Inline = true, SizeSource = Size, SeedMessages = seeds });
            Shell.SeedContent();
        }

        public static Harness Create(IReadOnlyList<IScrollItem>? seeds = null) => new(seeds);
    }

    /// <summary>高内容种子（30 条消息超出 24 行视口，保证浏览态可上滚）。</summary>
    private static IReadOnlyList<IScrollItem> TallSeeds(int count) =>
        Enumerable.Range(1, count).Select(static i => (IScrollItem)new AssistantMessageItem($"第 {i} 条消息 — 浏览退出历史保留填充内容")).ToList();

    private static KeyPress MouseKey(MouseKind kind, MouseButton button, int col, int row) =>
        new(KeyKind.Mouse, string.Empty, Mouse: new MouseEvent(kind, button, col, row, Shift: false, Meta: false, Ctrl: false));

    /// <summary>进入浏览态：滚轮上滚若干帧，渲染帧切换到视口高 − 1 的浏览帧。</summary>
    private static void EnterBrowse(Harness harness)
    {
        harness.Shell.RenderAndFlush();
        harness.Output.GetStringBuilder().Clear();

        for (var i = 0; i < 4; i++)
        {
            harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelUp, MouseButton.Left, 0, 0));
        }

        harness.Shell.RenderAndFlush();
        harness.Shell.RenderAndFlush();
        harness.Shell.RenderAndFlush();
        Assert.True(harness.Shell.View.Messages.ScrollTop > 0, "前置：浏览态消息区应已上滚");
        Assert.False(harness.Shell.View.Messages.Sticky, "前置：滚离底部");
        harness.Output.GetStringBuilder().Clear();
    }

    /// <summary>滚轮回底（WheelDown 回到底部）：退出浏览帧不得清保存行（ED3）。</summary>
    [Fact]
    public void ExitBrowse_WheelDown_ReanchorsWithoutErasingSavedLines()
    {
        var harness = Harness.Create(TallSeeds(30));
        EnterBrowse(harness);

        for (var i = 0; i < 8; i++)
        {
            harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.WheelDown, MouseButton.Left, 0, 0));
            harness.Shell.RenderAndFlush();
        }

        Assert.True(harness.Shell.View.Messages.Sticky, "回到底部应恢复钉底（退出浏览态）");
        Assert.DoesNotContain("\x1b[3J", harness.Output.ToString());
    }

    /// <summary>点回底胶囊：同一 ScrollMainToBottom 通道退出浏览，不得清保存行（ED3）。</summary>
    [Fact]
    public void ExitBrowse_ClickPill_ReanchorsWithoutErasingSavedLines()
    {
        var harness = Harness.Create(TallSeeds(30));
        EnterBrowse(harness);

        var front = harness.Shell.FrontBuffer ?? throw new InvalidOperationException("前置：FrontBuffer 应已分配");
        var (row, col) = LocatePill(front);
        harness.Shell.HandleRawKeyPress(MouseKey(MouseKind.Press, MouseButton.Left, col, row));
        harness.Shell.RenderAndFlush();

        Assert.True(harness.Shell.View.Messages.Sticky, "点胶囊应回到底部并退出浏览态");
        Assert.DoesNotContain("\x1b[3J", harness.Output.ToString());
    }

    /// <summary>Ctrl+End（ScrollMainToBottom 通道）退出浏览：不得清保存行（ED3）。</summary>
    [Fact]
    public void ExitBrowse_CtrlEnd_ReanchorsWithoutErasingSavedLines()
    {
        var harness = Harness.Create(TallSeeds(30));
        EnterBrowse(harness);

        harness.Shell.ScrollMainToBottom();
        harness.Shell.RenderAndFlush();

        Assert.True(harness.Shell.View.Messages.Sticky, "Ctrl+End 应回到底部并退出浏览态");
        Assert.DoesNotContain("\x1b[3J", harness.Output.ToString());
    }

    /// <summary>浏览态打字（非滚动键）退出浏览：不得清保存行（ED3）。</summary>
    [Fact]
    public void ExitBrowse_TypingChar_ReanchorsWithoutErasingSavedLines()
    {
        var harness = Harness.Create(TallSeeds(30));
        EnterBrowse(harness);

        harness.Shell.HandleKey(new ConsoleKeyInfo('x', ConsoleKey.A, shift: false, alt: false, control: false));
        harness.Shell.RenderAndFlush();

        Assert.True(harness.Shell.View.Messages.Sticky, "浏览态打字应退出浏览态并回到实时视图");
        Assert.DoesNotContain("\x1b[3J", harness.Output.ToString());
    }

    /// <summary>浏览态 Shift+Tab（BackTab，非滚动键）退出浏览：不得清保存行（ED3）。</summary>
    [Fact]
    public void ExitBrowse_BackTab_ReanchorsWithoutErasingSavedLines()
    {
        var harness = Harness.Create(TallSeeds(30));
        EnterBrowse(harness);

        harness.Shell.HandleRawKeyPress(KeyPress.Named(KeyKind.BackTab, shift: true));
        harness.Shell.RenderAndFlush();

        Assert.True(harness.Shell.View.Messages.Sticky, "浏览态 Shift+Tab 应退出浏览态并回到实时视图");
        Assert.DoesNotContain("\x1b[3J", harness.Output.ToString());
    }

    /// <summary>终端高度变化：软重锚定重绘，不清保存行（ED3）；宽度变化 reflow 兼容性另见报告说明。</summary>
    [Fact]
    public void ResizeRowsChange_SoftReanchorWithoutErasingSavedLines()
    {
        var harness = Harness.Create(TallSeeds(30));
        harness.Shell.RenderAndFlush();
        harness.Output.GetStringBuilder().Clear();

        harness.Size.Rows = 12;
        harness.Shell.RenderAndFlush();

        Assert.DoesNotContain("\x1b[3J", harness.Output.ToString());
    }

    /// <summary>短会话底部锚定：内容不足一屏时帧高 = 视口高 − 1（输入框贴底，旧行为帧高=内容高悬顶留白）。</summary>
    [Fact]
    public void ShortSession_FramePaddedToViewportBottom()
    {
        var harness = Harness.Create([new AssistantMessageItem("单条短消息")]);
        harness.Shell.RenderAndFlush();

        Assert.Equal(Rows - 1, (harness.Shell.BackBuffer ?? throw new InvalidOperationException("前置：BackBuffer 应已分配")).Rows);
    }

    /// <summary>TASK428 回归：24 行终端（恰在 CompactRowsThreshold 边界）进出 inline 浏览态时，
    /// 塌缩判定必须锚定终端真实行数（24 ≥ 阈值 → 不塌），不得因浏览帧 rows−1=23 误切 compact
    /// 把 footer 从 2 常驻行压成 1 行导致输入框基线跳一行。</summary>
    [Fact]
    public void EnterBrowse_AtCompactThreshold_KeepsMeterCostFooterRow()
    {
        var harness = Harness.Create(TallSeeds(30));
        harness.Shell.View.Footer = harness.Shell.View.Footer with { ContextUsedPercent = 9, SessionCostUsd = 0.1001m };
        harness.Shell.RenderAndFlush();
        EnterBrowse(harness);

        var front = harness.Shell.FrontBuffer ?? throw new InvalidOperationException("前置：FrontBuffer 应已分配");
        Assert.Equal(Rows - 1, front.Rows);
        Assert.Contains("费用", RowText.Of(front, front.Rows - 1, 0, Cols));
    }

    /// <summary>渲染帧上胶囊文案定位（按屏幕列宽逐格匹配 — 中文宽字符存储列与字符序号不同）。</summary>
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
}
