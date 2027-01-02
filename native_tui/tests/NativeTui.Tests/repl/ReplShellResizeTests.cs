namespace NativeTui.Tests.Repl;

/// <summary>
/// ReplShell resize 事件化测试 — ITerminalSizeSource 注入把终端尺寸从静态环境依赖（Console.Window*）
/// 解耦为可测事件源：inline 模式屏宽 = 尺寸源 cols（resize 敏感维度）、屏高 = 内容高（终端 rows 无关 — 
/// 唯 rows 不触发重建）；视口模式 cols/rows 均取自尺寸源；尺寸变化重建双缓冲并保留旧帧跨尺寸 diff
/// （_prevOverride = 旧 front，供 InlineComposer 增长 append / 宽度变 fullReset）。
/// </summary>
public sealed class ReplShellResizeTests
{
    /// <summary>构造测试 shell（inline 默认，StringWriter 收渲染输出，尺寸源可注入可控）。</summary>
    private static (ReplShell Shell, FakeTerminalSizeSource Size) CreateShell(bool inline = true)
    {
        var engine = new FakeReplEngine();
        var banner = new BannerItem("1.0.0", "test-model", "API 按量计费", "/tmp");
        var size = new FakeTerminalSizeSource(80, 24);
        var shell = new ReplShell(engine, banner, new StringWriter(), new ReplShellOptions { Inline = inline, SizeSource = size });
        return (shell, size);
    }

    /// <summary>尺寸注入 — inline 屏宽取尺寸源 cols、屏高 = max(视口高 − 1, 内容高)（TASK428 底部锚定；不读 Console.Window*）。</summary>
    [Fact]
    public void EnsureScreens_Inline_ColsFromSize_RowsAnchoredToViewport()
    {
        var (shell, size) = CreateShell();
        shell.SeedContent();
        shell.EnsureScreens();

        Assert.Equal(80, shell.BackBuffer!.Cols);
        Assert.Equal(Math.Max(8, Math.Max(size.Rows - 1, shell.View.MeasureContentHeight(80))), shell.BackBuffer!.Rows);
    }

    /// <summary>cols 变化 — 双缓冲按新宽重建（引用变化）+ 保留旧帧跨尺寸 diff（prevOverride = 旧屏）。</summary>
    [Fact]
    public void EnsureScreens_ColsChanged_RebuildsAndKeepsPrevFrame()
    {
        var (shell, size) = CreateShell();
        shell.SeedContent();
        shell.RenderAndFlush();
        var before = shell.BackBuffer!;

        size.Cols = 100;
        shell.EnsureScreens();

        Assert.Equal(100, shell.BackBuffer!.Cols);
        Assert.NotSame(before, shell.BackBuffer);
        Assert.NotNull(shell.PrevOverride);
    }

    /// <summary>尺寸不变 — 屏对象复用（不重建、无 prevOverride）。</summary>
    [Fact]
    public void EnsureScreens_SizeUnchanged_ReusesBuffers()
    {
        var (shell, _) = CreateShell();
        shell.SeedContent();
        shell.RenderAndFlush();
        var before = shell.BackBuffer!;

        shell.EnsureScreens();

        Assert.Same(before, shell.BackBuffer);
        Assert.Null(shell.PrevOverride);
    }

    /// <summary>inline 锚定帧高 = max(视口高 − 1, 内容高)（TASK428）：rows 变化改变锚定富余行时屏高随之
    /// 重建；cols 仍由尺寸源决定。内容超视口时屏高取内容高，rows 变化不改变帧高。</summary>
    [Fact]
    public void EnsureScreens_Inline_TerminalRowsChange_TracksAnchorSlack()
    {
        var (shell, size) = CreateShell();
        shell.SeedContent();
        shell.RenderAndFlush();

        size.Rows = 40;
        shell.EnsureScreens();

        var buffer = shell.BackBuffer;
        Assert.NotNull(buffer);
        Assert.Equal(80, buffer.Cols);
        Assert.Equal(Math.Max(8, Math.Max(39, shell.View.MeasureContentHeight(80))), buffer.Rows);
    }

    /// <summary>视口模式空帧零输出（6.13 — 基准 ink/terminal.ts diff.length===0 直接 return）：
    /// 帧间零变化且光标位未变 → 零字节输出（旧行为每帧恒发光标定位序列 ~8 字节背景流量）。</summary>
    [Fact]
    public void ViewportMode_NoChangeFrame_ZeroOutput()
    {
        var engine = new FakeReplEngine();
        var output = new StringWriter();
        var size = new FakeTerminalSizeSource(80, 24);
        var shell = new ReplShell(engine, new BannerItem("1", "m", "b", "/tmp"), output, new ReplShellOptions { Inline = false, SizeSource = size });
        shell.SeedContent();
        shell.RenderAndFlush();
        output.GetStringBuilder().Clear();

        shell.RenderAndFlush();

        Assert.Equal(0, output.ToString().Length);
    }

    /// <summary>inline 终端高度变化 — 物理屏已被终端 reflow 重排（相对光标模型失同步），
    /// 屏对象可复用但必须重新锚定重绘。TASK428：走软重锚定（ED2+归位整帧重绘，不发 ED3），
    /// 保留终端既有 scrollback；缺判定则零输出不自愈 — 物理光标与内部帧状态漂移到下一帧有变更才偶然恢复。</summary>
    [Fact]
    public void Inline_TerminalRowsChange_NextFrameSoftReanchorWithoutErasingSavedLines()
    {
        var engine = new FakeReplEngine();
        var output = new StringWriter();
        var size = new FakeTerminalSizeSource(80, 24);
        var shell = new ReplShell(engine, new BannerItem("1.0.0", "m", "b", "/tmp"), output, new ReplShellOptions { SizeSource = size });
        shell.SeedContent();
        shell.RenderAndFlush();
        output.GetStringBuilder().Clear();

        size.Rows = 12;
        shell.RenderAndFlush();

        var emitted = output.ToString();
        Assert.Contains("\x1b[2J", emitted);
        Assert.DoesNotContain("\x1b[3J", emitted);
    }

    /// <summary>
    /// 宽→窄→宽 resize 防护门禁：宽度变化必须按新 cols 重建并触发 FullReset（2J+3J），
    /// 当前帧的输入框边框与历史区同用一个 Screen（同宽）——防止"边框短、历史长"及旧帧残影回归。
    /// </summary>
    [Fact]
    public void Resize_WideNarrowWide_FullResetAndSameFrameWidth()
    {
        var engine = new FakeReplEngine();
        var output = new StringWriter();
        var size = new FakeTerminalSizeSource(100, 24);
        var shell = new ReplShell(engine, new BannerItem("1.0.0", "m", "b", "/tmp"), output, new ReplShellOptions { SizeSource = size });
        shell.SeedContent();
        shell.RenderAndFlush();

        size.Cols = 50;
        shell.RenderAndFlush();
        output.GetStringBuilder().Clear();
        size.Cols = 120;
        shell.RenderAndFlush();

        var emitted = output.ToString();
        Assert.True(emitted.Contains("\x1b[2J", StringComparison.Ordinal),
            "跨尺寸必须 FullReset，不然旧帧残影留在 scrollback");
        var screen = shell.FrontBuffer!;
        Assert.Equal(120, screen.Cols);
        // TASK422：主列左右留白后输入框边框绘制在主列内区（cols - 2*gutter），两侧 gutter 列留空。
        var gutter = TuiSpacing.EffectivePageGutterX(screen.Cols);
        var innerWidth = screen.Cols - 2 * gutter;
        Assert.True(Enumerable.Range(0, screen.Rows).Any(row =>
            RowText.Of(screen, row, gutter, innerWidth) == new string('─', innerWidth)),
            "输入框边框必须按当前帧主列宽绘制");
    }

    /// <summary>视口模式 — cols/rows 均取自尺寸源，任一变化触发重建。</summary>
    [Fact]
    public void EnsureScreens_Viewport_RowsFromSize_RebuildsOnChange()
    {
        var (shell, size) = CreateShell(inline: false);
        shell.SeedContent();
        shell.RenderAndFlush();
        var before = shell.BackBuffer!;

        Assert.Equal(24, before.Rows);

        size.Rows = 30;
        shell.EnsureScreens();

        Assert.Equal(30, shell.BackBuffer!.Rows);
        Assert.NotSame(before, shell.BackBuffer);
    }
}

/// <summary>测试用终端尺寸源（可变 Current — resize 场景确定性注入）。</summary>
internal sealed class FakeTerminalSizeSource(int cols, int rows) : ITerminalSizeSource
{
    public int Cols { get; set; } = cols;

    public int Rows { get; set; } = rows;

    public (int Cols, int Rows) Current => (Math.Max(20, Cols), Math.Max(8, Rows));
}
