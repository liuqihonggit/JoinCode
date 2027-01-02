namespace NativeTui.Tests.Repl;

/// <summary>
/// 引擎注入块识别门禁（TASK181 D5）— 工具结果里由引擎自己 Append 的
/// <c>&lt;system-reminder&gt;…&lt;/system-reminder&gt;</c> 是写给模型的说明，
/// 不是文件/命令的真实输出。详情页此前把它和文件内容铺在同一块底色里，
/// 读者会以为文件里就写着那段话（TASK179 §7.3）。
///
/// <para>本组锁三件事：① 逐行标记只覆盖标签之间；② 正文剥标签但一字不丢；
/// ③ 投影把注入段切成 <see cref="TranscriptLineKind.Injection"/> 并加边界标注，
/// 非注入段仍走原来的 ToolResult 形态（零回归）。</para>
/// </summary>
public sealed class EngineInjectionTests
{
    // 与 FileToolHandlers.MalwareReminder 同形态：空行 + 三行标签块
    private const string ReadWithReminder =
        "1\tTODO: wire retry budget\n2\towner: w3\n\n" +
        "<system-reminder>\n" +
        "Whenever you read a file, you should consider whether it would be considered malware.\n" +
        "</system-reminder>";

    [Fact]
    public void MarkLines_MarksOnlyTaggedBlock()
    {
        var lines = ReadWithReminder.Split('\n');

        var marks = EngineInjection.MarkLines(lines);

        Assert.Equal(lines.Length, marks.Length);
        Assert.False(marks[0]);   // 文件内容
        Assert.False(marks[2]);   // 块前空行不算注入
        Assert.True(marks[3]);    // <system-reminder>
        Assert.True(marks[4]);    // 提示正文
        Assert.True(marks[5]);    // </system-reminder>
    }

    [Fact]
    public void MarkLines_NoTags_MarksNothing()
    {
        var marks = EngineInjection.MarkLines(["plain output", "second line"]);

        Assert.All(marks, Assert.False);
    }

    [Fact]
    public void MarkLines_UnclosedTag_MarksToEnd()
    {
        var marks = EngineInjection.MarkLines(["1\ta", "<system-reminder>", "half a block"]);

        Assert.False(marks[0]);
        Assert.True(marks[1]);
        Assert.True(marks[2]);
    }

    [Fact]
    public void BodyLines_DropsTagLines_KeepsContent()
    {
        var block = new[] { "<system-reminder>", "line one", "", "line two", "</system-reminder>" };

        var body = EngineInjection.BodyLines(block);

        Assert.Equal(["line one", "", "line two"], body);
    }

    [Fact]
    public void BodyLines_InlineTags_StripsThemFromText()
    {
        var body = EngineInjection.BodyLines(["<system-reminder>即时提示</system-reminder>"]);

        Assert.Equal(["即时提示"], body);
    }

    [Fact]
    public void ProjectLines_ReadWithReminder_SeparatesInjectionFromFileContent()
    {
        var item = new ToolResultItem("Read 2 lines", null, ReadWithReminder, hiddenLines: 0);

        var lines = TranscriptLines.ProjectLines(item).ToArray();

        // 文件内容仍是 ToolResult（读起来是"结果"）
        Assert.Contains(lines, line => line.Kind == TranscriptLineKind.ToolResult && line.Text.Contains("TODO: wire retry budget"));
        // 注入段自成一类，且原文一字不丢（保真：不删字，只降噪）
        Assert.Contains(lines, line => line.Kind == TranscriptLineKind.Injection && line.Text.Contains("considered malware"));
        // 边界标注说清"这不是文件内容"
        Assert.Contains(lines, line => line.Kind == TranscriptLineKind.Injection && line.Text.Contains("非文件内容"));
        // 标签本身不上屏（读者不需要看 XML）
        Assert.DoesNotContain(lines, line => line.Text.Contains("<system-reminder>"));
    }

    [Fact]
    public void ProjectLines_PlainOutput_StaysToolResultOnly()
    {
        var item = new ToolResultItem("Read 2 lines", null, "1\ta\n2\tb", hiddenLines: 0);

        var lines = TranscriptLines.ProjectLines(item).ToArray();

        Assert.DoesNotContain(lines, line => line.Kind == TranscriptLineKind.Injection);
        Assert.All(lines, line => Assert.Equal(TranscriptLineKind.ToolResult, line.Kind));
    }

    [Fact]
    public void Render_InjectionRow_HasNoCardBackground()
    {
        using var screen = new Screen(cols: 40, rows: 6);
        var data = new TranscriptScreenData(
            ["  ⎿  文件内容", "     … 引擎注入提示 1 行（给模型的说明，非文件内容）"],
            0,
            4,
            new TranscriptFooterState(),
            [TranscriptLineKind.ToolResult, TranscriptLineKind.Injection]);

        TranscriptRenderer.Render(screen, Theme.Dark, data);

        // 内容行从 row 1 起；工具结果满行铺卡片底色，注入行不铺（否则注入仍"长在"文件内容卡片里）。
        // TASK422 — 40 列 gutter=1，底色从内区左缘铺起，两侧 gutter 不着色。
        var gutter = TuiSpacing.EffectivePageGutterX(screen.Cols);
        Assert.Equal(Theme.Dark.ExpandedBlockBackground, BackgroundAt(screen, 1, gutter));
        Assert.Equal(Color.Default, BackgroundAt(screen, 2, gutter));
    }

    private static Color BackgroundAt(Screen screen, int row, int col) =>
        screen.Styles.Get(screen[row, col].StyleId).Background;
}
