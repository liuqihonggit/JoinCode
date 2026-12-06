namespace NativeTui.Tests.Repl;

/// <summary>
/// StructuredDiff 渲染 golden 测试（M7-2 + TASK066 F1 gutter 增强）— DiffResultItem 带补丁的工具结果：
/// summary 行沿用 MessageResponse 形态（"  ⎿  " dim 前缀 + 默认正文）；
/// hunk 块 4 空格缩进 — header dim / 行 = 单列行号 gutter（" N " 右对齐 + marker 保留 — 基准
/// color-diff addLineNumber 形态，行号流推进自 hunk 头 "@@ -a,b +c,d @@"）+ added/removed 满行
/// DiffAdded/DiffRemoved 背景 + gutter decoration 前景 / context 整行 dim；
/// patch 全量渲染（基准 update 渲染完整 diff — FileWriteTool/UI.tsx L138-141），
/// 仅超 10 行预览上限折叠为 "… +N lines (Ctrl+O)"（上限对齐基准 Write MAX_LINES_TO_RENDER=10 先例）。
/// </summary>
public sealed class DiffResultItemTests
{
    /// <summary>构造 hunk（header 固定，行可变）。</summary>
    private static DiffHunk Hunk(params DiffLine[] lines) => new() { Header = "@@ -1,3 +1,4 @@", Lines = lines };

    /// <summary>构造 diff 行。</summary>
    private static DiffLine Line(DiffLineKind kind, string content) => new() { Kind = kind, Content = content };

    /// <summary>构造超预览上限的 patch（header + N 行，总行数 = 1 + N）。</summary>
    private static DiffHunk LongHunk(int lineCount) => new()
    {
        Header = "@@ -1,3 +1,4 @@",
        Lines = Enumerable.Range(0, lineCount).Select(i => Line(DiffLineKind.Context, $"line {i}")).ToArray(),
    };

    [Fact]
    public void Render_SummaryRowKeepsToolResultStyle()
    {
        using var screen = new Screen(cols: 40, rows: 4);
        var item = new DiffResultItem("Edited a.cs", [Hunk(Line(DiffLineKind.Added, "new line"))]);

        item.Render(screen, new Rect(0, 0, 40, 4), Theme.Dark);

        // row0 margin 留空；row1 = "  ⎿  " dim 前缀 + 增删统计（TASK069-M3 对齐基准
        // FileEditToolUpdatedMessage：文案默认样式，数字 bold）
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        var bold = screen.Styles.GetOrAdd(new TextStyle { Bold = true });
        Assert.Equal(new Rune(' '), screen[0, 0].Value);
        Assert.Equal(new Rune('⎿'), screen[1, 2].Value);
        Assert.Equal(dim, screen[1, 2].StyleId);
        Assert.Equal(new Rune('A'), screen[1, 5].Value);
        Assert.Equal(0, screen[1, 5].StyleId);
        Assert.Equal(new Rune('1'), screen[1, 11].Value);
        Assert.Equal(bold, screen[1, 11].StyleId);
        Assert.Equal("  ⎿  Added 1 line", RowText.Of(screen, 1, 0, 17));
    }

    [Fact]
    public void Render_SingleHunk_NoHeader_AddedLineColored()
    {
        using var screen = new Screen(cols: 40, rows: 4);
        var item = new DiffResultItem("Edited a.cs", [Hunk(Line(DiffLineKind.Added, "new line"))]);

        item.Render(screen, new Rect(0, 0, 40, 4), Theme.Dark);

        // TASK182 — 单 hunk 不出 "@@ … @@" 头（claude 的补丁块也没有这一行）：
        // 首行 diff 直接落在 row2，整行没有 '@'（多 hunk 的头由 Render_MultipleHunksAllRendered 覆盖）
        Assert.NotEqual(new Rune('@'), screen[2, 4].Value);

        // row2 = "     1 +new line"：gutter（" 1 "）+ marker 前景 DiffAddedWord + 背景 DiffAdded（decoration），
        // 正文前景 theme.Text + 同背景（TASK066 F1 — 基准 solid 绿条 + defaultStyle 前景）
        var addedGutter = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.DiffAddedWord, Background = Theme.Dark.DiffAdded });
        var addedBody = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Text, Background = Theme.Dark.DiffAdded });
        Assert.Equal(new Rune('1'), screen[2, 5].Value);
        Assert.Equal(new Rune('+'), screen[2, 7].Value);
        Assert.Equal(addedGutter, screen[2, 4].StyleId);
        Assert.Equal(addedGutter, screen[2, 5].StyleId);
        Assert.Equal(addedGutter, screen[2, 7].StyleId);
        Assert.Equal(addedBody, screen[2, 8].StyleId);
        Assert.Equal("     1 +new line", RowText.Of(screen, 2, 0, 16));
    }

    [Fact]
    public void Render_RemovedLineInDiffRemovedWordColor()
    {
        using var screen = new Screen(cols: 40, rows: 4);
        var item = new DiffResultItem("Edited a.cs", [Hunk(Line(DiffLineKind.Removed, "old line"))]);

        item.Render(screen, new Rect(0, 0, 40, 4), Theme.Dark);

        // removed 行流推进取 old 侧行号（oldStart=1）— gutter/marker DiffRemovedWord + 背景 DiffRemoved
        var removedGutter = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.DiffRemovedWord, Background = Theme.Dark.DiffRemoved });
        Assert.Equal(new Rune('-'), screen[2, 7].Value);
        Assert.Equal(removedGutter, screen[2, 4].StyleId);
        Assert.Equal(removedGutter, screen[2, 7].StyleId);
        Assert.Equal("     1 -old line", RowText.Of(screen, 2, 0, 16));
    }

    [Fact]
    public void Render_ContextLineDimmed()
    {
        using var screen = new Screen(cols: 40, rows: 4);
        var item = new DiffResultItem("Read 10 lines", [Hunk(Line(DiffLineKind.Context, "unchanged"))]);

        item.Render(screen, new Rect(0, 0, 40, 4), Theme.Dark);

        // context 行 = "     1  unchanged"（4 缩进 + gutter " 1 " + 空格 marker + 正文）整行 dim
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        Assert.Equal(new Rune('1'), screen[2, 5].Value);
        Assert.Equal(dim, screen[2, 4].StyleId);
        Assert.Equal(dim, screen[2, 5].StyleId);
        Assert.Equal(new Rune('u'), screen[2, 8].Value);
        Assert.Equal(dim, screen[2, 8].StyleId);
        Assert.Equal("     1  unchanged", RowText.Of(screen, 2, 0, 17));
    }

    [Fact]
    public void Render_DemoPatchShowsRedAndGreenLines()
    {
        // 回归（用户真实终端验收反馈）：SimulatedEngine 演示补丁渲染后预览窗口内必须可见红绿行 —
        // 4 行 hunk 全量渲染（≤10 行预览上限），Removed 行 DiffRemoved 背景 + Added 行 DiffAdded 背景
        // + gutter decoration 前景都在屏上（TASK066 F1 — SimulatedPatch 行号字段真值演示）
        var patch = SimulatedEngine.SimulatedPatch;
        using var screen = new Screen(cols: 80, rows: 2 + patch.Sum(static h => h.Lines.Length));

        var item = new DiffResultItem("Updated demo/simulated.cs (simulated)", patch);
        item.Render(screen, new Rect(0, 0, screen.Cols, screen.Rows), Theme.Dark);

        var removedGutter = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.DiffRemovedWord, Background = Theme.Dark.DiffRemoved });
        var addedGutter = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.DiffAddedWord, Background = Theme.Dark.DiffAdded });
        Assert.Equal("     1 -old behavior", RowText.Of(screen, 2, 0, 20));
        Assert.Equal(removedGutter, screen[2, 4].StyleId);
        Assert.Equal("     1 +new behavior + diff render", RowText.Of(screen, 3, 0, 34));
        Assert.Equal(addedGutter, screen[3, 4].StyleId);
    }

    [Fact]
    public void Render_CollapsesBeyondPreviewWithHint()
    {
        // 12 行（单 hunk 无头）> 预览上限 10 → 渲染前 10 行 + 折叠提示 +2
        using var screen = new Screen(cols: 40, rows: 2 + 10 + 1);
        var item = new DiffResultItem("Edited a.cs", [LongHunk(12)]);

        item.Render(screen, new Rect(0, 0, 40, screen.Rows), Theme.Dark);

        // row2..row11 预览 10 行（流推行号 1..10，digits=2）→ row12 折叠提示 dim
        var dim = screen.Styles.GetOrAdd(new TextStyle { Dim = true });
        Assert.Equal("      1  line 0", RowText.Of(screen, 2, 0, 15));
        Assert.Equal("     10  line 9", RowText.Of(screen, 11, 0, 15));
        Assert.Equal("    … +2 lines (Ctrl+O)", RowText.Of(screen, 12, 0, 23));
        Assert.Equal(dim, screen[12, 4].StyleId);
    }

    [Fact]
    public void Render_MultipleHunksAllRendered()
    {
        // 2 hunks（各 header + 1 行）共 4 行 ≤ 预览上限 → 全量渲染无折叠；
        // gutter 全 patch 统一 digits=1（hunk2 行号 9 为 max）— 行号 hunk1=1（new 流）/ hunk2=9（old 流）
        using var screen = new Screen(cols: 40, rows: 6);
        var item = new DiffResultItem("2 files", [
            Hunk(Line(DiffLineKind.Added, "a")),
            new DiffHunk { Header = "@@ -9 +9 @@", Lines = [Line(DiffLineKind.Removed, "b")] },
        ]);

        item.Render(screen, new Rect(0, 0, 40, 6), Theme.Dark);

        Assert.Equal("    @@ -1,3 +1,4 @@", RowText.Of(screen, 2, 0, 19));
        Assert.Equal("     1 +a", RowText.Of(screen, 3, 0, 9));
        Assert.Equal("    @@ -9 +9 @@", RowText.Of(screen, 4, 0, 15));
        Assert.Equal("     9 -b", RowText.Of(screen, 5, 0, 9));
    }

    [Fact]
    public void MeasureHeight_MarginPlusSummaryPlusRenderedPatchRows()
    {
        // patch 1 行（单 hunk 无头）→ 1 margin + 1 summary + 1 = 3（预览内全渲染）
        var fits = new DiffResultItem("s", [Hunk(Line(DiffLineKind.Added, "x"))]);
        Assert.Equal(3, fits.MeasureHeight(width: 80));

        // patch 4 行 ≤ 预览上限 10 → 1 + 1 + 4 = 6（全渲染无折叠）
        var collapsed = new DiffResultItem("s", [Hunk(
            Line(DiffLineKind.Context, "a"),
            Line(DiffLineKind.Context, "b"),
            Line(DiffLineKind.Context, "c"),
            Line(DiffLineKind.Context, "d"))]);
        Assert.Equal(6, collapsed.MeasureHeight(width: 80));

        // patch 12 行 > 预览 10 → 1 + 1 + 10 预览 + 1 折叠提示 = 13
        var overflow = new DiffResultItem("s", [LongHunk(12)]);
        Assert.Equal(13, overflow.MeasureHeight(width: 80));
    }

    [Fact]
    public void Patch_ExposedForDriverAssertions()
    {
        var hunks = new[] { Hunk(Line(DiffLineKind.Added, "x")) };
        var item = new DiffResultItem("summary", hunks);

        Assert.Equal("summary", item.Summary);
        Assert.Same(hunks, item.Patch);
    }

    [Fact]
    public void IsExpanded_DefaultsFalse()
    {
        Assert.False(new DiffResultItem("s", [Hunk(Line(DiffLineKind.Added, "x"))]).IsExpanded);
    }

    [Fact]
    public void ToggleExpand_RendersFullPatchWithoutCollapseHint()
    {
        // 12 行 patch（单 hunk 无头）：折叠 = 预览 10 + 提示 +2（高度 1+1+10+1=13）；展开 = 全量 12 行（1+1+12=14）
        using var screen = new Screen(cols: 40, rows: 2 + 12);
        var item = new DiffResultItem("Edited a.cs", [LongHunk(12)]);
        Assert.Equal(13, item.MeasureHeight(width: 80));

        item.ToggleExpand();

        Assert.True(item.IsExpanded);
        Assert.Equal(14, item.MeasureHeight(width: 80));
        item.Render(screen, new Rect(0, 0, 40, screen.Rows), Theme.Dark);
        // 展开态续行（line 10..11 → 流推行号 11..12，digits=2 — gutter " 11 "/" 12 " 右对齐）
        Assert.Equal("     11  line 10", RowText.Of(screen, 12, 0, 16));
        Assert.Equal("     12  line 11", RowText.Of(screen, 13, 0, 16));
    }

    [Fact]
    public void ToggleExpand_Twice_ReturnsToCollapsedPreview()
    {
        var item = new DiffResultItem("s", [LongHunk(12)]);

        item.ToggleExpand();
        item.ToggleExpand();

        Assert.False(item.IsExpanded);
        Assert.Equal(13, item.MeasureHeight(width: 80));
    }

    [Fact]
    public void ToggleExpand_WithinPreviewLimit_HeightUnchanged()
    {
        // patch 1 行 ≤ 预览上限 10：展开态无折叠提示，高度不变（展开只对超限 patch 有视觉差异）
        var item = new DiffResultItem("s", [Hunk(Line(DiffLineKind.Added, "x"))]);

        item.ToggleExpand();

        Assert.Equal(3, item.MeasureHeight(width: 80));
    }
}
