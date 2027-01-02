namespace NativeTui.Tests.Repl;

/// <summary>
/// 注入提示词折叠项测试（TASK145 — 每轮一条；TASK426 样式重构）：摘要行渲染（轮次 + 字符数 + tokenNote 回填）/
/// 唯一命中标识（多条按轮次区分点击目标）/ 展开内容为本轮系统提示词全文 / 窄宽屏自适应不溢出。
/// </summary>
public sealed class PromptContextItemTests
{
    private static string RowTextOf(Screen screen, int row, int width = 140) =>
        RowText.Of(screen, row, 0, width).TrimEnd();

    [Fact]
    public void RendersRoundAndCharsAndClickHint()
    {
        var item = new PromptContextItem(round: 2, promptChars: 50382, content: "提示词正文");
        using var screen = new Screen(cols: 140, rows: 3);

        Assert.Equal(1, item.MeasureHeight(140));
        item.Render(screen, new Rect(0, 0, 140, 3), Theme.Dark);

        var row = RowTextOf(screen, 0);
        Assert.Contains("第 2 轮注入", row);
        Assert.Contains("50382 字符", row);
        Assert.Contains("点击展开", row);
        Assert.DoesNotContain("📎", row);
        Assert.Equal("第 2 轮注入 · 提示词 50382 字符", item.Summary);
    }

    [Fact]
    public void TokenNote_Renders_WhenPromptTokensFilled()
    {
        var item = new PromptContextItem(round: 1, promptChars: 12307, content: "提示词正文") { PromptTokens = 4200 };
        using var screen = new Screen(cols: 140, rows: 3);

        item.Render(screen, new Rect(0, 0, 140, 3), Theme.Dark);

        Assert.Contains("约 4200 tokens", RowTextOf(screen, 0));
    }

    [Fact]
    public void ToolCount_RendersToolChip_WhenPresent()
    {
        var item = new PromptContextItem(round: 1, promptChars: 12307, content: "提示词正文", toolInventory: "rg: 搜索", toolCount: 3)
        {
            PromptTokens = 4200,
        };
        using var screen = new Screen(cols: 140, rows: 3);

        item.Render(screen, new Rect(0, 0, 140, 3), Theme.Dark);

        var row = RowTextOf(screen, 0);
        Assert.Contains("工具 3 个", row);
        Assert.Contains("约 4200 tokens", row);
        Assert.Equal("第 1 轮注入 · 提示词 12307 字符 · 工具 3 个", item.Summary);
    }

    [Fact]
    public void Hovered_UsesUnderline_NonHoveredUsesDim()
    {
        var previous = Environment.GetEnvironmentVariable("JCC_FORCE_MOUSE_TRACKING");
        Environment.SetEnvironmentVariable("JCC_FORCE_MOUSE_TRACKING", "1");
        try
        {
            var item = new PromptContextItem(round: 1, promptChars: 12307, content: "提示词正文");
            using var normalScreen = new Screen(cols: 140, rows: 1);

            item.Render(normalScreen, new Rect(0, 0, 140, 1), Theme.Dark);
            var normal = normalScreen.Styles.Get(normalScreen[0, 0].StyleId);
            Assert.True(normal.Dim);
            Assert.False(normal.Underline);

            using var hoverScreen = new Screen(cols: 140, rows: 1);
            item.IsHovered = true;
            item.Render(hoverScreen, new Rect(0, 0, 140, 1), Theme.Dark);
            var hovered = hoverScreen.Styles.Get(hoverScreen[0, 0].StyleId);
            Assert.True(hovered.Underline);
            Assert.False(hovered.Dim);
        }
        finally
        {
            Environment.SetEnvironmentVariable("JCC_FORCE_MOUSE_TRACKING", previous);
        }
    }

    [Fact]
    public void HitTestId_IsUniquePerRound_AndPrefixMatched()
    {
        var first = new PromptContextItem(round: 1, promptChars: 10, content: "一");
        var second = new PromptContextItem(round: 2, promptChars: 20, content: "二");

        Assert.NotEqual(first.HitTestId, second.HitTestId);
        Assert.True(PromptContextItem.IsPromptHit(first.HitTestId));
        Assert.True(PromptContextItem.IsPromptHit(second.HitTestId));
        Assert.False(PromptContextItem.IsPromptHit("tool-result:1"));
        Assert.False(PromptContextItem.IsPromptHit(null));
    }

    [Fact]
    public void ExpandedContent_IsThisRoundPromptBody()
    {
        var item = new PromptContextItem(round: 3, promptChars: 5, content: "系统提示词");

        Assert.Equal("系统提示词", item.ExpandedContent);
        Assert.False(item.Expanded);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    [InlineData(120)]
    public void MeasureHeight_StaysOne_AcrossWidths(int width)
    {
        var item = new PromptContextItem(round: 12, promptChars: 87432, content: "正文", toolInventory: "rg: 搜索", toolCount: 5)
        {
            PromptTokens = 4200,
        };

        Assert.Equal(1, item.MeasureHeight(width));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    [InlineData(120)]
    public void RenderedRow_FitsWidth_AndKeepsRoundAndChars(int width)
    {
        var item = new PromptContextItem(round: 12, promptChars: 87432, content: "正文", toolInventory: "rg: 搜索", toolCount: 5)
        {
            PromptTokens = 4200,
        };
        using var screen = new Screen(cols: width, rows: 1);

        item.Render(screen, new Rect(0, 0, width, 1), Theme.Dark);

        var row = RowTextOf(screen, 0, width);
        Assert.Contains("第 12 轮注入", row);
        Assert.Contains("87432 字符", row);
        Assert.DoesNotContain("📎", row);
        Assert.True(RuneWidth.OfText(row) <= width);
    }

    [Fact]
    public void WideScreen_ShowsAllChipsAndExpandHint()
    {
        var item = new PromptContextItem(round: 12, promptChars: 87432, content: "正文", toolInventory: "rg: 搜索", toolCount: 5)
        {
            PromptTokens = 4200,
        };
        using var screen = new Screen(cols: 120, rows: 1);

        item.Render(screen, new Rect(0, 0, 120, 1), Theme.Dark);

        var row = RowTextOf(screen, 0, 120);
        Assert.Contains("第 12 轮注入", row);
        Assert.Contains("87432 字符", row);
        Assert.Contains("工具 5 个", row);
        Assert.Contains("约 4200 tokens", row);
        Assert.Contains("点击展开", row);
        Assert.DoesNotContain("📎", row);
    }

    [Fact]
    public void NarrowScreen_DropsTrailingChips_WithoutOverflowOrHalfGlyph()
    {
        var item = new PromptContextItem(round: 1, promptChars: 123, content: "正文", toolInventory: "rg: 搜索", toolCount: 1)
        {
            PromptTokens = 42,
        };
        using var screen = new Screen(cols: 32, rows: 1);

        item.Render(screen, new Rect(0, 0, 32, 1), Theme.Dark);

        var row = RowTextOf(screen, 0, 32);
        Assert.Contains("第 1 轮注入", row);
        Assert.Contains("123 字符", row);
        Assert.DoesNotContain("工具 1 个", row);
        Assert.DoesNotContain("约 42 tokens", row);
        Assert.DoesNotContain("点击展开", row);
        Assert.DoesNotContain("📎", row);
        Assert.True(RuneWidth.OfText(row) <= 32);
    }
}
