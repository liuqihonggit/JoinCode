using NativeTui.Tests.Terminal;

namespace NativeTui.Tests.Repl;

/// <summary>
/// TASK417 — 首屏布局门禁（用户真机反馈：jcc 对话时 LOGO 最上方压着配置/诊断说明行）。
/// 对照参考（Claude Code / Kimi Code）：字标上方零说明行；状态/诊断行退到字标下方；
/// 默认配置入口改为 footer 右下常驻短提示；超宽启动行按显示列宽折行，不再在右缘被硬裁。
/// </summary>
public sealed class StartupLayoutTests
{
    private const int Cols = 80;
    private const string FooterHint = "配置 /config · 配置地图 /config guide";

    private static (ReplShell Shell, StringWriter Output) CreateShell(
        int cols = Cols, int rows = 24, string? footerHint = null, params string[] startupLines)
    {
        var engine = new FakeReplEngine();
        var banner = new BannerItem("1.0.0", "test-model", "API 按量计费", "/tmp");
        var size = new FakeTerminalSizeSource(cols, rows);
        var output = new StringWriter();
        var shell = new ReplShell(engine, banner, output, new ReplShellOptions
        {
            Inline = true,
            SizeSource = size,
            FooterHint = footerHint,
        });
        foreach (var line in startupLines)
        {
            shell.AddStartupLine(line);
        }

        shell.SeedContent();
        return (shell, output);
    }

    /// <summary>种子顺序：banner 必须是消息列表首项，所有启动行都排在它后面。</summary>
    [Fact]
    public void SeedContent_BannerIsFirstItem_StartupLinesFollowBelow()
    {
        var (shell, _) = CreateShell(
            startupLines: [ReplShell.EngineStartingLine, "配置地图与扩展目录说明：/config guide"]);
        var items = shell.View.Messages.Items.ToList();

        Assert.IsType<BannerItem>(items[0]);
        var startupIndexes = items
            .Select((item, index) => (item, index))
            .Where(pair => pair.item is StartupLineItem)
            .Select(pair => pair.index)
            .ToList();
        Assert.Equal(new[] { 1, 2 }, startupIndexes);
    }

    /// <summary>真渲染门禁：启动状态行画在字标下方；字标上方（含留白行）不得出现任何启动说明文字。</summary>
    [Fact]
    public void Render_StartupStatusLine_AppearsBelowLogo_NoTextAboveBanner()
    {
        var (shell, output) = CreateShell(startupLines: [ReplShell.EngineStartingLine]);
        var terminal = new VirtualTerminal(Cols, 24);

        shell.RenderAndFlush();
        terminal.Feed(output.ToString());
        var viewport = terminal.Viewport();

        var logoRow = Array.FindIndex(viewport, line => line.Contains("▀▀▀▀█", StringComparison.Ordinal));
        var statusRow = Array.FindIndex(viewport, line => line.Contains(ReplShell.EngineStartingLine, StringComparison.Ordinal));
        Assert.True(logoRow >= 0, "首屏必须画出 JCC 字标");
        Assert.True(statusRow > logoRow, $"启动状态行应在字标下方（logo={logoRow}, status={statusRow}）");
        for (var row = 0; row < logoRow; row++)
        {
            Assert.Equal(string.Empty, viewport[row].Trim());
        }
    }

    /// <summary>footer 常驻提示经 ReplShellOptions.FooterHint 种子到右下 dim 槽（不再出现在字标上方）。</summary>
    [Fact]
    public void SeedContent_FooterHint_ProjectsToFooterNotification()
    {
        var (shell, _) = CreateShell(footerHint: FooterHint);

        Assert.Equal(FooterHint, shell.View.Footer.Notification);
    }

    /// <summary>未传 FooterHint 时静态通知槽保持 null（不改变既有默认布局）。</summary>
    [Fact]
    public void SeedContent_WithoutFooterHint_LeavesFooterNotificationNull()
    {
        var (shell, _) = CreateShell();

        Assert.Null(shell.View.Footer.Notification);
    }

    /// <summary>页脚提示横幅：提示文字出现在字标下方（右下页脚区域），字标行本身不含提示。</summary>
    [Fact]
    public void Render_FooterHint_ShowsBelowBannerInFooterArea()
    {
        var (shell, output) = CreateShell(cols: 110, footerHint: FooterHint);
        var terminal = new VirtualTerminal(110, 24);

        shell.RenderAndFlush();
        terminal.Feed(output.ToString());
        var viewport = terminal.Viewport();

        var logoRow = Array.FindIndex(viewport, line => line.Contains("▀▀▀▀█", StringComparison.Ordinal));
        var hintRow = Array.FindIndex(viewport, line => line.Contains(FooterHint, StringComparison.Ordinal));
        Assert.True(logoRow >= 0, "首屏必须画出 JCC 字标");
        Assert.True(hintRow > logoRow, $"配置提示应位于字标下方页脚（logo={logoRow}, hint={hintRow}）");
        Assert.False(viewport[logoRow].Contains(FooterHint, StringComparison.Ordinal));
    }

    /// <summary>超宽启动行折行而不是右缘硬裁：MeasureHeight 随行数增长，折行拼接后文本逐字完整。</summary>
    [Fact]
    public void StartupLine_LongText_WrapsWithoutTruncation()
    {
        const string text = "配置: C:/very/long/path/settings.yml · auth.yml — /config list 看生效值，/config check 自检";
        var item = new StartupLineItem(text);
        var height = item.MeasureHeight(40);

        Assert.True(height >= 2, $"40 列下应折成多行，实际高度 {height}");
        using var screen = new Screen(cols: 40, rows: height);
        item.Render(screen, new Rect(0, 0, 40, height), Theme.Dark);
        var rendered = string.Join(" ", Enumerable.Range(0, height)
            .Select(row => RowText.Of(screen, row, 0, 40).TrimEnd()));
        Assert.Equal(text, rendered);
    }

    /// <summary>折行后的每一行都保持 Diagnostic 语义色（Warning），不会首行黄后续行丢色。</summary>
    [Fact]
    public void StartupLine_DiagnosticWrapped_AllRowsUseWarningStyle()
    {
        const string text = "[diag] 开关: MouseTracking=True Hover=True ClickExpand=True SlashArgCompletion=True SlashArgEnterTyped=True";
        var item = new StartupLineItem(text, StartupLineKind.Diagnostic);
        var height = item.MeasureHeight(36);

        Assert.True(height >= 2);
        using var screen = new Screen(cols: 36, rows: height);
        item.Render(screen, new Rect(0, 0, 36, height), Theme.Dark);
        var warnId = screen.Styles.GetOrAdd(new TextStyle { Foreground = Theme.Dark.Warning });
        for (var row = 0; row < height; row++)
        {
            Assert.Equal(warnId, screen[row, 0].StyleId);
        }
    }

    /// <summary>空启动行仍占 1 行（旧布局兜底），渲染不抛。</summary>
    [Fact]
    public void StartupLine_EmptyText_MeasuresOneRow()
    {
        var item = new StartupLineItem(string.Empty);

        Assert.Equal(1, item.MeasureHeight(80));
        using var screen = new Screen(cols: 20, rows: 1);
        item.Render(screen, new Rect(0, 0, 20, 1), Theme.Dark);
        Assert.Equal(string.Empty, RowText.Of(screen, 0, 0, 20).TrimEnd());
    }
}
