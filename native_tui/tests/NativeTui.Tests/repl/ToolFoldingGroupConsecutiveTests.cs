namespace NativeTui.Tests.Repl;

/// <summary>
/// 工具折叠分组聚合开关（<c>ToolFoldingPolicy.GroupConsecutive</c>）测试 — 对齐 Kimi Code 2.6
/// `/settings` 折叠密度：开关关闭（0）时连续同类工具调用逐项落位、不合并为聚合组；默认开启（1）
/// 保持既有聚合行为（Read/Grep/Glob 连续同类吸收进 <see cref="CollapsedToolGroupItem"/>）。
/// 纯收录口径（<see cref="ToolGroupAggregator.Accepts(string, bool)"/>）与 Driver 路由两层对照。
/// </summary>
[Collection("EnvFlags")]
public sealed class ToolFoldingGroupConsecutiveTests
{
    /// <summary>环境变量 scope — 设置覆盖值并在 Dispose 还原原始值（null = 未设置）。</summary>
    private sealed class EnvScope : IDisposable
    {
        private readonly string _var;
        private readonly string? _original;

        public EnvScope(string var, string? value)
        {
            _var = var;
            _original = Environment.GetEnvironmentVariable(_var);
            Environment.SetEnvironmentVariable(_var, value);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(_var, _original);
    }

    /// <summary>构造 Driver + 视图（80 行大终端 — 不触发小终端塌缩，路由只走聚合/逐条二分）。</summary>
    private static (ReplBridgeDriver Driver, ReplView View) CreateDriver()
    {
        var view = new ReplView();
        var spinner = new SpinnerItem();
        var banner = new BannerItem("1.0.0", "m", "b", "/tmp");
        view.Messages.Add(banner);
        view.Messages.Add(spinner);
        var driver = new ReplBridgeDriver(view, spinner, banner, sizeSource: new FakeTerminalSizeSource(80, 80));
        return (driver, view);
    }

    private static IReadOnlyList<IScrollItem> ItemsOf(ReplView view) => view.Messages.Items;

    /// <summary>关闭聚合开关 — 收录口径拒绝全部工具（Read/Grep/Glob/Bash/Edit 均不纳入组）。</summary>
    [Fact]
    public void GroupingOff_AcceptsNoTool()
    {
        Assert.False(ToolGroupAggregator.Accepts("Read", groupConsecutive: false));
        Assert.False(ToolGroupAggregator.Accepts("Grep", groupConsecutive: false));
        Assert.False(ToolGroupAggregator.Accepts("Glob", groupConsecutive: false));
        Assert.False(ToolGroupAggregator.Accepts("Bash", groupConsecutive: false));
        Assert.False(ToolGroupAggregator.Accepts("Edit", groupConsecutive: false));
    }

    /// <summary>开启聚合开关 — 收录口径保持既有 Read/Grep/Glob 三类（旧断言不变）。</summary>
    [Fact]
    public void GroupingOn_AcceptsReadGrepGlobOnly()
    {
        Assert.True(ToolGroupAggregator.Accepts("Read", groupConsecutive: true));
        Assert.True(ToolGroupAggregator.Accepts("Grep", groupConsecutive: true));
        Assert.True(ToolGroupAggregator.Accepts("Glob", groupConsecutive: true));
        Assert.False(ToolGroupAggregator.Accepts("Bash", groupConsecutive: true));
        Assert.False(ToolGroupAggregator.Accepts("Edit", groupConsecutive: true));
    }

    /// <summary>真机桥接事件工具名为槽位 id 小写（read/grep/glob）— 收录口径必须同样命中。</summary>
    [Fact]
    public void GroupingOn_AcceptsLowercaseRuntimeToolIds()
    {
        Assert.True(ToolGroupAggregator.Accepts("read", groupConsecutive: true));
        Assert.True(ToolGroupAggregator.Accepts("grep", groupConsecutive: true));
        Assert.True(ToolGroupAggregator.Accepts("glob", groupConsecutive: true));
        Assert.False(ToolGroupAggregator.Accepts("bash", groupConsecutive: true));
        Assert.False(ToolGroupAggregator.Accepts("edit", groupConsecutive: true));
        Assert.False(ToolGroupAggregator.Accepts("read", groupConsecutive: false));
    }

    /// <summary>真机小写 read 连续到达 — Driver 聚合成单组且读取计数正确（回归真机未聚合缺陷）。</summary>
    [Fact]
    public void GroupingOn_DriverAggregatesLowercaseConsecutiveReads_SingleGroup()
    {
        var (driver, view) = CreateDriver();

        driver.Apply(new BridgeEvent.TurnStarted());
        driver.Apply(new BridgeEvent.ToolCall("read", """{"file_path": "a.cs"}"""));
        driver.Apply(new BridgeEvent.ToolCall("read", """{"file_path": "b.cs"}"""));

        Assert.Empty(ItemsOf(view).OfType<ToolCallItem>());
        var group = Assert.Single(ItemsOf(view).OfType<CollapsedToolGroupItem>());
        Assert.Equal(2, group.Aggregator.ReadCount);
        Assert.Equal(0, group.Aggregator.SearchCount);
        Assert.True(group.IsActive);
    }

    /// <summary>开关关闭（env=0）— 连续两条 Read 逐项落位：无聚合组项、两条逐条 ToolCallItem。</summary>
    [Fact]
    public void GroupingOff_DriverRoutesConsecutiveReads_PerItem()
    {
        using var scope = new EnvScope("JCC_TUI_PARAM_TOOLFOLDINGPOLICY_GROUPCONSECUTIVE", "0");
        var (driver, view) = CreateDriver();

        driver.Apply(new BridgeEvent.TurnStarted());
        driver.Apply(new BridgeEvent.ToolCall("Read", """{"file_path": "a.cs"}"""));
        driver.Apply(new BridgeEvent.ToolCall("Read", """{"file_path": "b.cs"}"""));

        Assert.Empty(ItemsOf(view).OfType<CollapsedToolGroupItem>());
        Assert.Equal(2, ItemsOf(view).OfType<ToolCallItem>().Count());
    }

    /// <summary>默认开启（yml=1，无 env 覆盖）— 连续两条 Read 仍聚合为单个组项（旧行为逐字不变）。</summary>
    [Fact]
    public void GroupingOn_DriverAggregatesConsecutiveReads_SingleGroup()
    {
        var (driver, view) = CreateDriver();

        driver.Apply(new BridgeEvent.TurnStarted());
        driver.Apply(new BridgeEvent.ToolCall("Read", """{"file_path": "a.cs"}"""));
        driver.Apply(new BridgeEvent.ToolCall("Read", """{"file_path": "b.cs"}"""));

        Assert.Empty(ItemsOf(view).OfType<ToolCallItem>());
        var group = Assert.Single(ItemsOf(view).OfType<CollapsedToolGroupItem>());
        Assert.Equal(2, group.Aggregator.ReadCount);
        Assert.True(group.IsActive);
    }
}
