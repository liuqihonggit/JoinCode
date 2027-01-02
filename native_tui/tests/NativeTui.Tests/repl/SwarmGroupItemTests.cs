namespace NativeTui.Tests.Repl;

/// <summary>
/// 蜂群编队内联树卡片回归测试 — SwarmUpdated 原地 upsert、树形/嵌套/DAG 依赖渲染、
/// 组头与节点点击交互及 JCC_NO_CLICK_EXPAND 开关二值断言。
/// </summary>
public sealed class SwarmGroupItemTests
{
    private static string RowText(Screen screen, int row, int width = 100) =>
        RowTextCore(screen, row, width);

    private static string RowTextCore(Screen screen, int row, int width)
    {
        var sb = new System.Text.StringBuilder(width);
        for (var c = 0; c < width; c++)
        {
            var cell = screen[row, c];
            if (cell.Width == CellWidth.SpacerTail) continue;
            sb.Append(cell.Value.Value == 0 ? ' ' : (char)cell.Value.Value);
        }

        return sb.ToString().TrimEnd();
    }

    private static IReadOnlyList<SwarmNodeSnapshot> SampleNodes() =>
    [
        new("n1", "researcher", "调研代码结构", "completed", Depth: 0, ToolUses: 3, Tokens: 4200, LastActivity: "Read"),
        new("n2", "coder", "实现蜂群视图", "running", Depth: 0, DependsOn: ["n1"], ToolUses: 2, Tokens: 5100, LastActivity: "Edit"),
        new("n3", "reviewer", "等待上游完成", "pending", Depth: 1, DependsOn: ["n2"]),
    ];

    [Fact]
    public void SwarmUpdated_UpsertsInPlace_AndRendersTreeWithDagDeps()
    {
        var view = new ReplView();
        var spinner = new SpinnerItem();
        var banner = new BannerItem("1.0.0", "m", "b", "/tmp");
        var driver = new ReplBridgeDriver(view, spinner, banner);
        view.Messages.Add(banner);
        view.Messages.Add(spinner);

        driver.Apply(new BridgeEvent.TurnStarted());
        driver.Apply(new BridgeEvent.SwarmUpdated("sw-1", "dag", SampleNodes(), ElapsedMs: 18000));
        driver.Apply(new BridgeEvent.SwarmUpdated("sw-1", "dag", SampleNodes(), ElapsedMs: 19000));

        var group = Assert.Single(view.Messages.Items.OfType<SwarmGroupItem>());
        Assert.Equal(3, group.Nodes.Count);
        Assert.Equal(5, group.MeasureHeight(100));

        using var screen = new Screen(100, 8);
        group.Render(screen, new Rect(0, 0, 100, 8), Theme.Dark);

        var header = RowText(screen, 1);
        Assert.Contains("蜂群 [dag]", header);
        Assert.Contains("运行中 1/3", header);
        Assert.Contains("✓ 1", header);
        Assert.Contains("9.3k tokens", header);
        Assert.Contains("19s", header);

        var row2 = RowText(screen, 2);
        var row3 = RowText(screen, 3);
        var row4 = RowText(screen, 4);
        Assert.Contains("├─ ● researcher (调研代码结构)", row2);
        Assert.Contains("├─ ● coder (实现蜂群视图)", row3);
        Assert.Contains("← [n1]", row3);
        Assert.Contains("└─ ○ reviewer (等待上游完成)", row4);
        Assert.Contains("← [n2]", row4);
    }

    [Fact]
    public void ClickHeaderAndNode_TogglesCollapseAndDetail_RespectsClickExpandSwitch()
    {
        var prev = Environment.GetEnvironmentVariable("JCC_NO_CLICK_EXPAND");
        try
        {
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", null);
            var group = new SwarmGroupItem("sw-2", "parallel");
            group.ApplySnapshot("parallel", SampleNodes(), 5000);
            var view = new ReplView();
            view.Messages.Add(group);
            using var screen = new Screen(100, 12);
            view.Render(screen, Theme.Dark);

            // 命中表注册组头（row=1）与第 2 个节点（row=3）
            var headerHit = view.HitTests.HitTest(1, 5);
            var nodeHit = view.HitTests.HitTest(3, 5);
            Assert.Equal("swarm-header:sw-2", headerHit);
            Assert.Equal("swarm-node:sw-2:n2", nodeHit);

            var output = new StringWriter();
            var shell = new ReplShell(new FakeReplEngine(), new BannerItem("1.0.0", "m", "b", "/tmp"), output,
                new ReplShellOptions { SizeSource = new FakeTerminalSizeSource(100, 20), SeedMessages = [group] });
            shell.SeedContent();
            shell.RenderAndFlush();

            // TASK422 — BlockGap=1 项间留白叠加 BannerBottomGap/InputGapY，消息行位相对旧节奏整体下移，
            // 不再按 banner 高度推算固定行号；从渲染结算帧取蜂群组框，按组内行位
            // （margin 0 / 组头 1 / n1 2 / n2 3）定位点击行，与命中表注册矩形同源。
            var groupFrame = shell.View.Messages.LastRenderedFrames
                .Single(frame => ReferenceEquals(frame.Item, group)).Frame;
            var headerRow = groupFrame.Y + 1;
            var nodeRow = groupFrame.Y + 3;

            shell.HandleRawKeyPress(new KeyPress(KeyKind.Mouse, string.Empty,
                Mouse: new MouseEvent(MouseKind.Press, MouseButton.Left, 5, nodeRow, false, false, false)));
            Assert.Equal("n2", group.ExpandedNodeId);
            Assert.Equal(7, group.MeasureHeight(100));

            // 关闭开关后点击组头不再折叠
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", "1");
            shell.HandleRawKeyPress(new KeyPress(KeyKind.Mouse, string.Empty,
                Mouse: new MouseEvent(MouseKind.Press, MouseButton.Left, 5, headerRow, false, false, false)));
            Assert.True(group.IsExpanded);
        }
        finally
        {
            Environment.SetEnvironmentVariable("JCC_NO_CLICK_EXPAND", prev);
        }
    }
}
