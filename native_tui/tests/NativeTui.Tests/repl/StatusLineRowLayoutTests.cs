namespace NativeTui.Tests.Repl;

/// <summary>
/// 状态栏行对齐布局测试 — 4 种对齐（left/center/right/spread）× 宽屏/窄屏/CJK/空段/单段：
/// 列位纯函数断言；非法对齐取值回退 right（旧行为）。
/// </summary>
public sealed class StatusLineRowLayoutTests
{
    [Theory]
    [InlineData("left", StatusLineAlign.Left)]
    [InlineData("center", StatusLineAlign.Center)]
    [InlineData("right", StatusLineAlign.Right)]
    [InlineData("spread", StatusLineAlign.Spread)]
    [InlineData(null, StatusLineAlign.Right)]
    [InlineData("", StatusLineAlign.Right)]
    [InlineData("bogus", StatusLineAlign.Right)]
    [InlineData(" LEFT", StatusLineAlign.Left)]
    [InlineData("SPREAD", StatusLineAlign.Spread)]
    public void Parse_KnownValueOrFallbackToRight(string? raw, StatusLineAlign expected)
    {
        Assert.Equal(expected, StatusLineRowLayout.Parse(raw));
    }

    [Fact]
    public void Left_PlacesSegmentAtFrameX()
    {
        var layout = StatusLineRowLayout.Layout("abc", StatusLineAlign.Left, frameX: 0, frameRight: 60);

        Assert.Single(layout);
        Assert.Equal(("abc", 0), layout[0]);
    }

    [Fact]
    public void Center_CentersSegmentWithinFrame()
    {
        // "abc" 宽 3，帧宽 60 → 左缘 (60-3)/2 = 28
        var layout = StatusLineRowLayout.Layout("abc", StatusLineAlign.Center, frameX: 0, frameRight: 60);

        Assert.Single(layout);
        Assert.Equal(("abc", 28), layout[0]);
    }

    [Fact]
    public void Right_PlacesSegmentAtFrameRightMinusWidth()
    {
        var layout = StatusLineRowLayout.Layout("abc", StatusLineAlign.Right, frameX: 0, frameRight: 60);

        Assert.Single(layout);
        Assert.Equal(("abc", 57), layout[0]);
    }

    [Fact]
    public void Spread_DistributesSegmentsAcrossFrame()
    {
        // 三段各宽 1，总宽 3，帧宽 60：空隙 57 / 2 间隔 = 28 余 1（余数摊到首个间隔）
        var layout = StatusLineRowLayout.Layout("A|B|C", StatusLineAlign.Spread, frameX: 0, frameRight: 60);

        Assert.Equal(3, layout.Count);
        Assert.Equal(("A", 0), layout[0]);
        Assert.Equal(("B", 30), layout[1]);
        Assert.Equal(("C", 59), layout[2]);
    }

    [Fact]
    public void Spread_SingleSegment_FallsBackRightCompact()
    {
        var layout = StatusLineRowLayout.Layout("abc", StatusLineAlign.Spread, frameX: 0, frameRight: 60);

        Assert.Single(layout);
        Assert.Equal(("abc", 57), layout[0]);
    }

    [Fact]
    public void Spread_NarrowScreen_FallsBackCompactJoinRightAligned()
    {
        // 帧宽 3：总宽 3 ≥ 帧宽 → 降级紧凑拼接；单空格形态宽 5 放不下，去空格为 "ABC" 恰好 3 列
        var layout = StatusLineRowLayout.Layout("A|B|C", StatusLineAlign.Spread, frameX: 0, frameRight: 3);

        Assert.Single(layout);
        Assert.Equal("ABC", layout[0].Text);
        Assert.Equal(0, layout[0].Col);
    }

    [Fact]
    public void Spread_EmptySegments_FallsBackOriginalText()
    {
        var layout = StatusLineRowLayout.Layout("| |", StatusLineAlign.Spread, frameX: 0, frameRight: 60);

        Assert.Single(layout);
        Assert.Equal("| |", layout[0].Text);
    }

    [Fact]
    public void Layout_CountsCjkDisplayWidth()
    {
        // "状态" 宽 4，帧宽 60 → 居中左缘 (60-4)/2 = 28
        var layout = StatusLineRowLayout.Layout("状态", StatusLineAlign.Center, frameX: 0, frameRight: 60);

        Assert.Single(layout);
        Assert.Equal(("状态", 28), layout[0]);
    }

    [Fact]
    public void Left_NarrowScreen_StaysAtFrameX()
    {
        var layout = StatusLineRowLayout.Layout("abc", StatusLineAlign.Left, frameX: 2, frameRight: 4);

        Assert.Single(layout);
        Assert.Equal(("abc", 2), layout[0]);
    }

    [Fact]
    public void Center_NarrowScreen_ClampsToFrameX()
    {
        // "abc" 宽 3 ≥ 帧宽 2 → 居中左缘夹紧到 frameX
        var layout = StatusLineRowLayout.Layout("abc", StatusLineAlign.Center, frameX: 2, frameRight: 4);

        Assert.Single(layout);
        Assert.Equal(("abc", 2), layout[0]);
    }

    [Fact]
    public void Right_NarrowScreen_ClampsToFrameX()
    {
        var layout = StatusLineRowLayout.Layout("abc", StatusLineAlign.Right, frameX: 2, frameRight: 4);

        Assert.Single(layout);
        Assert.Equal(("abc", 2), layout[0]);
    }

    [Fact]
    public void Spread_CjkSegments_DistributeByDisplayWidth()
    {
        // 三段各宽 2，总宽 6，帧宽 60：空隙 54 / 2 = 27
        var layout = StatusLineRowLayout.Layout("左|中|右", StatusLineAlign.Spread, frameX: 0, frameRight: 60);

        Assert.Equal(3, layout.Count);
        Assert.Equal(("左", 0), layout[0]);
        Assert.Equal(("中", 29), layout[1]);
        Assert.Equal(("右", 58), layout[2]);
    }
}
