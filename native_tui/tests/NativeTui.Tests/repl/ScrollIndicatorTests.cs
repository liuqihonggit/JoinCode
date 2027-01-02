namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK427 功能 1 — 滚动位置指示器测试（<c>ReplView.ScrollIndicator</c>，默认 1）：
/// 消息区右侧留白 gutter 最右列全高画细轨 <c>│</c>，滑块 <c>┃</c> 位置随 ScrollTop 变化；
/// 开关关闭零绘制；窄屏无右侧留白不覆盖正文；内容不可滚动不渲染。布局形态对齐
/// <see cref="JumpToBottomPillTests"/> 既有直渲染 harness。
/// </summary>
public sealed class ScrollIndicatorTests
{
    private static ReplView TallReplView(int count)
    {
        var view = new ReplView();
        for (var i = 0; i < count; i++)
        {
            view.Messages.Add(new UserMessageItem($"消息{i}"));
        }

        return view;
    }

    private static bool IsGlyph(Screen screen, int row, int col, char glyph) =>
        screen[row, col].Value == new Rune(glyph);

    private static int? FindThumbRow(Screen screen, int col)
    {
        for (var row = 0; row < screen.Rows; row++)
        {
            if (IsGlyph(screen, row, col, '┃'))
            {
                return row;
            }
        }

        return null;
    }

    private static int CountTrackRows(Screen screen, int col)
    {
        var count = 0;
        for (var row = 0; row < screen.Rows; row++)
        {
            if (IsGlyph(screen, row, col, '│'))
            {
                count++;
            }
        }

        return count;
    }

    [Fact]
    public void Enabled_Scrollable_RendersTrackAndThumb_ThumbMovesWithScrollTop()
    {
        using var screen = new Screen(80, 10);
        var view = TallReplView(15);

        view.Render(screen, Theme.Dark);
        Assert.True(view.Messages.MaxScroll > 0, "前置：内容超出视口可滚动");
        var col = screen.Cols - 1;
        Assert.True(CountTrackRows(screen, col) > 0);
        var thumbBottom = FindThumbRow(screen, col);
        Assert.NotNull(thumbBottom);

        view.Messages.ScrollBy(-view.Messages.MaxScroll);
        view.Render(screen, Theme.Dark);
        var thumbTop = FindThumbRow(screen, col);
        Assert.NotNull(thumbTop);
        Assert.NotEqual(thumbBottom.Value, thumbTop.Value);
    }

    [Fact]
    public void Disabled_NoIndicatorGlyphsInLastColumn()
    {
        using var screen = new Screen(80, 10);
        var view = TallReplView(15);
        view.ScrollIndicator = false;

        view.Render(screen, Theme.Dark);

        var col = screen.Cols - 1;
        for (var row = 0; row < screen.Rows; row++)
        {
            Assert.False(IsGlyph(screen, row, col, '│'));
            Assert.False(IsGlyph(screen, row, col, '┃'));
        }
    }

    [Fact]
    public void NarrowScreen_NoGutter_DoesNotCoverLastColumn()
    {
        using var screen = new Screen(20, 10);
        var view = TallReplView(15);

        view.Render(screen, Theme.Dark);

        for (var row = 0; row < screen.Rows; row++)
        {
            Assert.False(IsGlyph(screen, row, 19, '│'));
            Assert.False(IsGlyph(screen, row, 19, '┃'));
        }
    }

    [Fact]
    public void NotScrollable_NoIndicator()
    {
        using var screen = new Screen(80, 20);
        var view = TallReplView(2);

        view.Render(screen, Theme.Dark);

        Assert.Equal(0, view.Messages.MaxScroll);
        var col = screen.Cols - 1;
        for (var row = 0; row < screen.Rows; row++)
        {
            Assert.False(IsGlyph(screen, row, col, '│'));
            Assert.False(IsGlyph(screen, row, col, '┃'));
        }
    }
}
