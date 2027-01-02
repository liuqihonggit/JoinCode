namespace NativeTui.Tests.Markdown;

/// <summary>
/// Markdown 布局器测试（M7-4）— 块模型 → 物理行投影，对齐基准 formatToken 映射：
/// heading h1=bold+italic+underline、h2+=bold；blockquote 每行 ▎ dim 前缀 + 内容 italic
///（修复青蛙TUI 前缀只加一次的坑）；列表 2 空格/层缩进 + "- "/"N. " 前缀（有序分级编号）；
/// code 原文逐行；hr = "---"；表格 "| … |" + "---" 分隔行；块间空行 = 基准 Box gap=1。
/// </summary>
public sealed class MarkdownLayoutTests
{
    /// <summary>构造文本段。</summary>
    private static MarkdownSegment Seg(string text, MarkdownStyle style = MarkdownStyle.None) => new(text, style);

    /// <summary>构造表格单元格（段列表）。</summary>
    private static IReadOnlyList<MarkdownSegment> Cell(params MarkdownSegment[] segments) => segments;

    [Fact]
    public void Layout_ParagraphWrapsToWidth()
    {
        var doc = new MarkdownDocument([new MarkdownParagraph([Seg("aaaa bbbb cccc")])]);

        var lines = MarkdownLayout.Layout(doc, width: 10);

        Assert.Equal(["aaaa bbbb", "cccc"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_ParagraphPreservesSegmentStyles()
    {
        var doc = new MarkdownDocument([new MarkdownParagraph([Seg("plain "), Seg("code", MarkdownStyle.Code)])]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        var line = Assert.Single(lines);
        Assert.Equal(2, line.Count);
        Assert.Equal(("plain ", MarkdownStyle.None), (line[0].Text, line[0].Style));
        Assert.Equal(("code", MarkdownStyle.Code), (line[1].Text, line[1].Style));
    }

    [Fact]
    public void Layout_Heading1AddsBoldItalicUnderline()
    {
        // TASK426 回归锁：HeadingScale=0 时布局产物逐位回退旧 h1 三修饰（无语义位叠加）。
        WithTypography("Typography.HeadingScale", 0, static () =>
        {
            var doc = new MarkdownDocument([new MarkdownHeading(1, [Seg("Title")])]);

            var lines = MarkdownLayout.Layout(doc, width: 80);

            var line = Assert.Single(lines);
            Assert.Equal(MarkdownStyle.Bold | MarkdownStyle.Italic | MarkdownStyle.Underline, line[0].Style);
        });
    }

    [Fact]
    public void Layout_Heading2AndBeyondAddsBoldOnly()
    {
        // TASK426 回归锁：HeadingScale=0 时 h2+ 仅 Bold（无语义位叠加）。
        WithTypography("Typography.HeadingScale", 0, static () =>
        {
            foreach (var level in new[] { 2, 3, 6 })
            {
                var doc = new MarkdownDocument([new MarkdownHeading(level, [Seg("Sub")])]);

                var line = Assert.Single(MarkdownLayout.Layout(doc, width: 80));

                Assert.Equal(MarkdownStyle.Bold, line[0].Style);
            }
        });
    }

    [Fact]
    public void Layout_HeadingScaleEnabled_AppendsLevelSemanticBits()
    {
        // TASK426：HeadingScale=1（默认）— 旧基础 flags 保留，另叠加 Heading1..4 语义位（H4+ 归 Heading4）。
        var cases = new[]
        {
            (Level: 1, Bit: MarkdownStyle.Heading1, Base: MarkdownStyle.Bold | MarkdownStyle.Italic | MarkdownStyle.Underline),
            (Level: 2, Bit: MarkdownStyle.Heading2, Base: MarkdownStyle.Bold),
            (Level: 3, Bit: MarkdownStyle.Heading3, Base: MarkdownStyle.Bold),
            (Level: 6, Bit: MarkdownStyle.Heading4, Base: MarkdownStyle.Bold),
        };

        foreach (var (level, bit, baseStyle) in cases)
        {
            var doc = new MarkdownDocument([new MarkdownHeading(level, [Seg("Sub")])]);

            var line = Assert.Single(MarkdownLayout.Layout(doc, width: 80));

            Assert.Equal(baseStyle | bit, line[0].Style);
        }
    }

    [Fact]
    public void Layout_HierarchyDisabled_HeadingFlagsFallBackToBase()
    {
        // TASK426 回归锁：Typography.Hierarchy=0 总开关关闭时，标题不叠加任何 Heading 语义位。
        WithTypography("Typography.Hierarchy", 0, static () =>
        {
            var h1 = Assert.Single(MarkdownLayout.Layout(
                new MarkdownDocument([new MarkdownHeading(1, [Seg("Title")])]), width: 80));
            Assert.Equal(MarkdownStyle.Bold | MarkdownStyle.Italic | MarkdownStyle.Underline, h1[0].Style);

            var h2 = Assert.Single(MarkdownLayout.Layout(
                new MarkdownDocument([new MarkdownHeading(2, [Seg("Sub")])]), width: 80));
            Assert.Equal(MarkdownStyle.Bold, h2[0].Style);
        });
    }

    [Fact]
    public void Layout_QuotePrefixesEveryLineWithDimBarAndItalicBody()
    {
        // 引用含 2 行内容（换行由窄宽度触发）→ 每行都要有 ▎ 前缀（修复青蛙TUI 坑2：前缀只加一次）
        var doc = new MarkdownDocument([new MarkdownQuote([new MarkdownParagraph([Seg("aaaa bbbb cccc")])])]);

        var lines = MarkdownLayout.Layout(doc, width: 8);

        Assert.Equal(3, lines.Count);
        foreach (var line in lines)
        {
            Assert.Equal("▎ ", line[0].Text);
            Assert.Equal(MarkdownStyle.Dim, line[0].Style);
        }

        // 内容宽 = 8 - 2（▎ 前缀）= 6 → "aaaa"/"bbbb"/"cccc"；内容段叠 Italic
        Assert.Equal(("aaaa", MarkdownStyle.Italic), (lines[0][1].Text, lines[0][1].Style));
        Assert.Equal("bbbb", lines[1][1].Text);
    }

    [Fact]
    public void Layout_UnorderedListUsesDashPrefix()
    {
        var doc = new MarkdownDocument([new MarkdownList(false, 0,
        [
            new MarkdownListItem([new MarkdownParagraph([Seg("first")])]),
            new MarkdownListItem([new MarkdownParagraph([Seg("second")])]),
        ])]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(["- first", "- second"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_OrderedListNumbersFromStart()
    {
        var doc = new MarkdownDocument([new MarkdownList(true, 3,
        [
            new MarkdownListItem([new MarkdownParagraph([Seg("a")])]),
            new MarkdownListItem([new MarkdownParagraph([Seg("b")])]),
        ])]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(["3. a", "4. b"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_NestedListIndentsTwoSpacesPerDepth()
    {
        var doc = new MarkdownDocument([new MarkdownList(false, 0,
        [
            new MarkdownListItem(
            [
                new MarkdownParagraph([Seg("outer")]),
                new MarkdownList(false, 0, [new MarkdownListItem([new MarkdownParagraph([Seg("inner")])])]),
            ]),
        ])]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(["- outer", "  - inner"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_ListItemWrappedBodyAlignsWithPrefix()
    {
        var doc = new MarkdownDocument([new MarkdownList(false, 0,
        [
            new MarkdownListItem([new MarkdownParagraph([Seg("aaaa bbbb cccc")])]),
        ])]);

        var lines = MarkdownLayout.Layout(doc, width: 10);

        Assert.Equal(["- aaaa", "  bbbb", "  cccc"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_CodeRendersLinesVerbatim()
    {
        var doc = new MarkdownDocument([new MarkdownCode("cs", "var a = 1;\nvar b = 2;")]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(["var a = 1;", "var b = 2;"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_RuleRendersTripleDash()
    {
        var doc = new MarkdownDocument([new MarkdownRule()]);

        var line = Assert.Single(MarkdownLayout.Layout(doc, width: 80));

        Assert.Equal("---", PlainText(line));
    }

    [Fact]
    public void Layout_TableRendersBoxBorders()
    {
        // TASK107 — 表格改 box 边框（对齐基准 MarkdownTable.tsx renderBorderLine：
        // ┌─┬─┐ / │ │ / ├─┼─┤ / 行间 ├─┼─┤ / └─┴─┘），不再把 GFM 源码的 "| --- |" 直接上屏。
        // 1 行数据（a | bbbbbbb）；列宽 = max(显示宽, 3)：col0 = max("Name"=4, "a"=1) = 4；col1 = max("Value"=5, "bbbbbbb"=7) = 7
        // 表头恒居中（TASK069-M4 — 基准 Headers always centered），数据列无标记 = 左对齐
        var doc = new MarkdownDocument([new MarkdownTable(
            [Cell(Seg("Name")), Cell(Seg("Value"))],
            [[Cell(Seg("a")), Cell(Seg("bbbbbbb"))]])]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(
        [
            "┌──────┬─────────┐",
            "│ Name │  Value  │",
            "├──────┼─────────┤",
            "│ a    │ bbbbbbb │",
            "└──────┴─────────┘",
        ], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_TableHonorsColumnAlignment()
    {
        // TASK069-M4 — GFM 对齐：左 / 中 / 右；余数偏右（对齐基准 padAligned）；表头恒居中
        var doc = new MarkdownDocument([new MarkdownTable(
            [Cell(Seg("L")), Cell(Seg("C")), Cell(Seg("R"))],
            [[Cell(Seg("x")), Cell(Seg("y")), Cell(Seg("z"))]],
            [MarkdownTableAlign.Left, MarkdownTableAlign.Center, MarkdownTableAlign.Right])]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(
        [
            "┌─────┬─────┬─────┐",
            "│  L  │  C  │  R  │",
            "├─────┼─────┼─────┤",
            "│ x   │  y  │   z │",
            "└─────┴─────┴─────┘",
        ], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_TableMultipleRows_SeparatesRowsWithMiddleBorder()
    {
        var doc = new MarkdownDocument([new MarkdownTable(
            [Cell(Seg("k")), Cell(Seg("v"))],
            [
                [Cell(Seg("a")), Cell(Seg("1"))],
                [Cell(Seg("b")), Cell(Seg("2"))],
            ])]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(
        [
            "┌─────┬─────┐",
            "│  k  │  v  │",
            "├─────┼─────┤",
            "│ a   │ 1   │",
            "├─────┼─────┤",
            "│ b   │ 2   │",
            "└─────┴─────┘",
        ], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_TableHeaderCellsCarryBoldAndTableHeaderBit()
    {
        // TASK426：表头单元格叠加 Bold + TableHeader 语义位；对齐/列宽/边框字符/行数与纯文本均不变。
        var doc = new MarkdownDocument([new MarkdownTable(
            [Cell(Seg("Name")), Cell(Seg("Value"))],
            [[Cell(Seg("a")), Cell(Seg("bbbbbbb"))]])]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(
        [
            "┌──────┬─────────┐",
            "│ Name │  Value  │",
            "├──────┼─────────┤",
            "│ a    │ bbbbbbb │",
            "└──────┴─────────┘",
        ], lines.Select(PlainText));

        var headerCells = lines[1].Where(static segment => segment.Style.HasFlag(MarkdownStyle.TableHeader)).ToArray();
        Assert.Equal(2, headerCells.Length);
        Assert.All(headerCells, static segment => Assert.True(segment.Style.HasFlag(MarkdownStyle.Bold)));
        Assert.Equal("Name", headerCells[0].Text);
        Assert.Equal("Value", headerCells[1].Text);

        // 数据行不携带表头位
        Assert.DoesNotContain(lines[3], static segment => segment.Style.HasFlag(MarkdownStyle.TableHeader));
    }

    [Fact]
    public void Layout_CodeBlockLinesCarryCodeBlockBit_VerbatimText()
    {
        // TASK426：代码块正文行携 CodeBlock 语义位；文本逐行原文，宽度/高度不变。
        var doc = new MarkdownDocument([new MarkdownCode("cs", "var a = 1;\nvar b = 2;")]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(["var a = 1;", "var b = 2;"], lines.Select(PlainText));
        Assert.All(lines, static line =>
        {
            var segment = Assert.Single(line);
            Assert.Equal(MarkdownStyle.CodeBlock, segment.Style);
        });
    }

    [Fact]
    public void Layout_BlocksSeparatedByBlankLine()
    {
        var doc = new MarkdownDocument(
        [
            new MarkdownParagraph([Seg("para")]),
            new MarkdownCode("txt", "code"),
        ]);

        var lines = MarkdownLayout.Layout(doc, width: 80);

        Assert.Equal(["para", "", "code"], lines.Select(PlainText));
    }

    [Fact]
    public void Layout_CjkTextWrapsPerRune()
    {
        var doc = new MarkdownDocument([new MarkdownParagraph([Seg("中文字符测试")])]);

        var lines = MarkdownLayout.Layout(doc, width: 4);

        Assert.Equal(["中文", "字符", "测试"], lines.Select(PlainText));
    }

    /// <summary>在指定 Typography 开关取值下执行动作（try/finally 还原环境变量，避免测试间污染）。</summary>
    private static void WithTypography(string key, int value, Action action)
    {
        var envName = TuiParams.EnvNameOf(key);
        var previous = Environment.GetEnvironmentVariable(envName);
        Environment.SetEnvironmentVariable(envName, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, previous);
        }
    }

    /// <summary>拼接一行全部段的纯文本。</summary>
    private static string PlainText(IReadOnlyList<MarkdownSegment> line) =>
        string.Concat(line.Select(static segment => segment.Text));
}
