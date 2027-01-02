namespace NativeTui.Tests.Snapshot;

/// <summary>
/// ReferenceScene 采集场景测试 — L2 截图校准的 C# 侧确定性数据源（80×24 固定场景）：
/// ① 前三行为启动 banner（默认档半块字标 JCC + 信息列；与 compare_reference.py 的 banner region 提取对齐，
///    该工具比对旧 clawd 图形时需以 JCC_TUI_BANNER=classic 采集）
/// ② 存在以全宽 ─ 线开头的输入框边框行（与 py 的 prompt region 提取对齐）
/// ③ 整帧字节确定（同一进程内两次调用 Ordinal 相等 — approved 快照的前提）
/// ④ 整帧 ANSI 落 approved 快照（Verify 模式：首跑生成 received 供审核）。
/// </summary>
public sealed class ReferenceSceneTests : IDisposable
{
    private readonly string? _previousMargin = Environment.GetEnvironmentVariable("JCC_NO_BANNER_MARGIN");
    private readonly string? _previousIcons = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_BANNERITEM_INFOICONS");
    private readonly string? _previousGutter = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_SPACING_PAGEGUTTERX");
    private readonly string? _previousBlockGap = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_SPACING_BLOCKGAP");
    private readonly string? _previousBannerGap = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_SPACING_BANNERBOTTOMGAP");
    private readonly string? _previousInputPad = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_SPACING_INPUTPADDINGX");
    private readonly string? _previousInputGap = Environment.GetEnvironmentVariable("JCC_TUI_PARAM_SPACING_INPUTGAPY");

    /// <summary>场景是固定 80×24 的整帧；关闭 banner 上留白，使整帧行数与内容布局不随留白开关变化（留白由 banner 测试守）。
    /// TASK418：既有 approved 快照守旧布局 — 显式关闭信息列图标（默认开）。
    /// TASK422：既有 approved 快照守旧全出血布局 — 显式把主列留白/项间留白/banner 底留白/输入框内边距与上下留白置 0（留白由 422 测试守）。</summary>
    public ReferenceSceneTests()
    {
        Environment.SetEnvironmentVariable("JCC_NO_BANNER_MARGIN", "1");
        Environment.SetEnvironmentVariable("JCC_TUI_PARAM_BANNERITEM_INFOICONS", "0");
        Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SPACING_PAGEGUTTERX", "0");
        Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SPACING_BLOCKGAP", "0");
        Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SPACING_BANNERBOTTOMGAP", "0");
        Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SPACING_INPUTPADDINGX", "0");
        Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SPACING_INPUTGAPY", "0");
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("JCC_NO_BANNER_MARGIN", _previousMargin);
        Environment.SetEnvironmentVariable("JCC_TUI_PARAM_BANNERITEM_INFOICONS", _previousIcons);
        Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SPACING_PAGEGUTTERX", _previousGutter);
        Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SPACING_BLOCKGAP", _previousBlockGap);
        Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SPACING_BANNERBOTTOMGAP", _previousBannerGap);
        Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SPACING_INPUTPADDINGX", _previousInputPad);
        Environment.SetEnvironmentVariable("JCC_TUI_PARAM_SPACING_INPUTGAPY", _previousInputGap);
    }

    [Fact]
    public void ComposeAnsi_FirstThreeRowsAreBannerWordmark()
    {
        var rows = ReferenceScene.ComposeAnsi().Split('\n');
        Assert.True(rows.Length >= ReferenceScene.Height, $"总行数应 >= {ReferenceScene.Height}");
        // 默认档：字标占满 3 行，信息列（bold jcc + 版本）在其右侧
        var first = StripAnsi(rows[0]);
        Assert.StartsWith("▀▀▀▀█ █▀▀▀█ █▀▀▀█", first);
        Assert.Contains("jcc v", first);
        Assert.StartsWith("    █ █     █    ", StripAnsi(rows[1]));
        Assert.StartsWith("▀▄▄ ▀ █▄▄ ▀ █▄▄ ▀", StripAnsi(rows[2]));
    }

    [Fact]
    public void ComposeAnsi_ContainsFullWidthPromptRuleRow()
    {
        var rows = ReferenceScene.ComposeAnsi().Split('\n');
        var promptY = Array.FindIndex(rows, row => StripAnsi(row).StartsWith(new string('─', ReferenceScene.Width)));
        Assert.True(promptY >= 0, "应存在以 80 个 ─ 开头的输入框边框行（py region 提取依赖此特征）");
    }

    /// <summary>剥掉 SGR/CSI 序列只留可见字符（与 py cells() 的 TOKEN 剔除语义对齐）。</summary>
    private static string StripAnsi(string row) =>
        System.Text.RegularExpressions.Regex.Replace(row, @"\x1b\[[0-?]*[ -/]*[@-~]", string.Empty);

    [Fact]
    public void ComposeAnsi_IsDeterministic()
    {
        Assert.Equal(ReferenceScene.ComposeAnsi(), ReferenceScene.ComposeAnsi());
    }

    [Fact]
    public void ComposeAnsi_Snapshot()
    {
        SnapshotVerifier.Verify(ReferenceScene.ComposeAnsi(), "reference_scene");
    }
}
