namespace NativeTui.Host.Tests;

/// <summary>
/// TASK417 — host 启动摘要收编门禁：默认只留引擎状态行（配置入口改由 footer 常驻短提示承载），
/// 不再把配置路径/地图两行压在 LOGO 上方；JCC_TUI_VERBOSE_STARTUP=1 才在字标下方展开完整 4 行摘要。
/// </summary>
public sealed class StartupLinesTests
{
    [Fact]
    public void BuildStartupLines_Default_ContainsOnlyStartupStatus_NoConfigSummary()
    {
        var lines = Program.BuildStartupLines(verboseStartup: false);

        Assert.Contains(lines, line => line.Text == ReplShell.EngineStartingLine);
        Assert.DoesNotContain(lines, line => line.Text.Contains("settings.yml", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Text.Contains("/config", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildStartupLines_Verbose_AppendsFullConfigSummaryInOrder()
    {
        var lines = Program.BuildStartupLines(verboseStartup: true);
        var summary = ConfigSurfaceCatalog.BuildStartupSummary();

        Assert.Equal(ReplShell.EngineStartingLine, lines[0].Text);
        for (var i = 0; i < summary.Count; i++)
        {
            Assert.Equal(summary[i], lines[1 + i].Text);
        }
    }

    [Fact]
    public void BuildStartupFooterHint_PointsToConfigCommands()
    {
        var hint = ConfigSurfaceCatalog.BuildStartupFooterHint();

        Assert.Contains("/config", hint, StringComparison.Ordinal);
        Assert.Contains("/config guide", hint, StringComparison.Ordinal);
    }
}
