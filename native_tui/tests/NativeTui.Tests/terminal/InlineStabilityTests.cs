namespace NativeTui.Tests.Terminal;

/// <summary>
/// TASK428 稳定帧门禁（组装器层）—— 长会话稳定运行期间，scrollback 区非布局变化不得触发
/// FullReset（EraseSavedLines/ED3 擦历史）；布局高度变化走差量追加/软重锚定，保留终端 scrollback：
/// ① 同行数（布局未变）：scrollback 行的字符/样式/闪烁相位差异忽略，可视区照常差分；
/// ② 收缩（含长会话帧高仍 ≥ 视口）：软重锚定 ED2+归位整帧重画，不发 ED3；
/// ③ 增长：追加行，不清屏不清历史；
/// ④ 软重锚定公开路径只清可见区，不清保存行。
/// 断言用 <see cref="VirtualTerminal"/> 真画出来，避免"看字符串猜画面"。
/// </summary>
public sealed class InlineStabilityTests
{
    private static string Compose(Screen? prev, Screen next, int viewportRows, CursorPos prevCursor, CursorPos frameEnd, out CursorPos nextCursor) =>
        new InlineComposer().Compose(prev, next, viewportRows, prevCursor, frameEnd, out nextCursor);

    /// <summary>同行数 + scrollback 行样式翻转（Pending→Success 改色/图标、组头闪烁相位）：不可达行忽略，
    /// 不升级 FullReset，不发 ED3；可视区差异仍差分写入。</summary>
    [Fact]
    public void SameRowCount_ScrollbackStyleFlip_IgnoredWithoutReset()
    {
        using var prev = new Screen(cols: 10, rows: 3);
        using var next = new Screen(cols: 10, rows: 3);
        prev.WriteText(0, 0, "aaa", styleId: 0);
        prev.WriteText(1, 0, "bbb");
        prev.WriteText(2, 0, "ccc");
        next.WriteText(0, 0, "aaa", styleId: 1);
        next.WriteText(1, 0, "bbb");
        next.WriteText(2, 0, "CCC");

        var output = Compose(prev, next, viewportRows: 2, prevCursor: new(0, 2), frameEnd: new(0, 2), out _);

        Assert.DoesNotContain("\x1b[2J", output);
        Assert.DoesNotContain("\x1b[3J", output);
        Assert.Contains("CCC", output);
    }

    /// <summary>长会话帧高收缩（收缩后仍 ≥ 视口）：软重锚定 ED2+归位整帧重画，不发 ED3；
    /// 视口尾部为本帧内容，旧顶行留在终端历史里。</summary>
    [Fact]
    public void Shrink_TallFrame_RepaintsTailWithoutErasingSavedLines()
    {
        var terminal = new VirtualTerminal(cols: 12, rows: 10);
        using var tall = new Screen(cols: 12, rows: 30);
        for (var row = 0; row < 30; row++)
        {
            tall.WriteText(row, 0, $"L{row:00}");
        }

        terminal.Feed(Compose(null, tall, viewportRows: 10, new(0, 0), new CursorPos(0, 29), out var cursor));
        var beforeText = string.Join(" | ", terminal.AllLines());

        using var shortScreen = new Screen(cols: 12, rows: 15);
        for (var row = 0; row < 15; row++)
        {
            shortScreen.WriteText(row, 0, $"N{row}");
        }

        var shrink = Compose(tall, shortScreen, viewportRows: 10, cursor, new CursorPos(0, 14), out _);
        Assert.DoesNotContain("\x1b[3J", shrink);
        terminal.Feed(shrink);

        // RenderSlice 每行收尾 CRLF（帧占 Rows+1 物理行）：15 行帧在 10 行终端滚出 6 行，
        // 可见尾窗自 N6 起（N0..N5 留在历史），末行之后为光标行。
        var viewport = terminal.Viewport();
        Assert.Equal("N6", viewport[0]);
        Assert.Equal("N14", viewport[8]);
        Assert.True(terminal.FindAnywhere("L00") >= 0,
            $"scrollback 顶部行必须保留（3J 会把它清掉）— 首帧后: {beforeText} — 之后: {string.Join(" | ", terminal.AllLines())}");
    }

    /// <summary>增长方向不受稳定帧门禁误伤：追加行不清屏、不清保存行（回归护栏）。</summary>
    [Fact]
    public void Growth_AppendsWithoutReset()
    {
        using var prev = new Screen(cols: 10, rows: 5);
        using var next = new Screen(cols: 10, rows: 7);
        prev.WriteText(0, 0, "keep");
        next.WriteText(0, 0, "keep");
        next.WriteText(5, 0, "five");
        next.WriteText(6, 0, "six");

        var output = Compose(prev, next, viewportRows: 10, new(0, 4), new CursorPos(0, 6), out _);

        Assert.DoesNotContain("\x1b[2J", output);
        Assert.DoesNotContain("\x1b[3J", output);
        Assert.Contains("five", output);
        Assert.Contains("six", output);
    }

    /// <summary>软重锚定公开路径（退出浏览/高度变化）：ED2 清视口 + 归位整帧重画，不发 ED3 清保存行。</summary>
    [Fact]
    public void Reanchor_ErasesVisibleArea_NotSavedLines()
    {
        var composer = new InlineComposer(hyperlinksSupported: false);
        using var next = new Screen(cols: 10, rows: 3);
        next.WriteText(0, 0, "top");
        next.WriteText(1, 0, "mid");
        next.WriteText(2, 0, "tail");

        var output = composer.Reanchor(next, new CursorPos(3, 2), new CursorPos(0, 2), out var nextCursor);

        Assert.StartsWith("\x1b[2J\x1b[H", output);
        Assert.DoesNotContain("\x1b[3J", output);
        Assert.Contains("top", output);
        Assert.Contains("mid", output);
        Assert.Contains("tail", output);
        Assert.Equal(new CursorPos(0, 2), nextCursor);
    }
}
