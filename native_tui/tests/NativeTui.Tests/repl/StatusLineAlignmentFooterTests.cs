namespace NativeTui.Tests.Repl;

/// <summary>
/// FooterBar 自定义状态行对齐渲染测试 — 默认 right 旧行为逐字符不变；
/// left/center/spread 落位与窄屏降级经真机帧渲染断言（覆盖 FooterState 对齐传递链路）。
/// </summary>
public sealed class StatusLineAlignmentFooterTests
{
    [Fact]
    public void Left_StatusLine_RendersAtFrameLeft()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { StatusLine = "状态行", StatusLineAlignment = StatusLineAlign.Left };

        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, state);

        Assert.Equal("状态行", RowText.Of(screen, 1, 0, 6));
    }

    [Fact]
    public void Center_StatusLine_RendersCentered()
    {
        // "状态行" 宽 6，帧宽 60 → 居中左缘 (60-6)/2 = 27
        using var screen = new Screen(cols: 60, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { StatusLine = "状态行", StatusLineAlignment = StatusLineAlign.Center };

        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, state);

        Assert.Equal("状态行", RowText.Of(screen, 1, 27, 6));
    }

    [Fact]
    public void Right_Default_StatusLineUnchangedRightAligned()
    {
        // 旧行为回归保护：宽 6 → 右缘 60，左缘 54
        using var screen = new Screen(cols: 60, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { StatusLine = "状态行" };

        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, state);

        Assert.Equal(StatusLineAlign.Right, state.StatusLineAlignment);
        Assert.Equal("状态行", RowText.Of(screen, 1, 54, 6));
    }

    [Fact]
    public void Spread_DistributesCjkSegmentsAcrossFrame()
    {
        using var screen = new Screen(cols: 60, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { StatusLine = "左|中|右", StatusLineAlignment = StatusLineAlign.Spread };

        footer.Render(screen, new Rect(0, 0, 60, 2), Theme.Dark, state);

        Assert.Equal("左", RowText.Of(screen, 1, 0, 2));
        Assert.Equal("中", RowText.Of(screen, 1, 29, 2));
        Assert.Equal("右", RowText.Of(screen, 1, 58, 2));
    }

    [Fact]
    public void Spread_NarrowScreen_FallsBackCompactJoinWithoutOverflow()
    {
        // 帧宽 6：三段总宽 6 ≥ 帧宽 → 降级紧凑拼接，不截断不越界
        using var screen = new Screen(cols: 6, rows: 2);
        var footer = new FooterBar();
        var state = new FooterState { StatusLine = "左|中|右", StatusLineAlignment = StatusLineAlign.Spread };

        footer.Render(screen, new Rect(0, 0, 6, 2), Theme.Dark, state);

        var row = RowText.Of(screen, 1, 0, 6);
        Assert.Contains("左", row);
        Assert.Contains("中", row);
        Assert.Contains("右", row);
    }
}
