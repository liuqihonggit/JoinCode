namespace McpToolDispatch.Tests.Execution;

/// <summary>DSG062 P2-5 / TASK317：工具健康显式状态机、阈值边界与策略 YAML 严格加载测试。</summary>
public sealed class ToolHealthStateMachineTests {
    private static string LoadDefaultYaml() {
        using var stream = typeof(ToolHealthPolicy).Assembly.GetManifestResourceStream(ToolHealthPolicy.ResourceName)
            ?? throw new InvalidOperationException("缺少内嵌资源 " + ToolHealthPolicy.ResourceName);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }

    private static async Task<ToolHealthRecord> RequireRecordAsync(ToolHealthMonitor monitor, string name)
        => await monitor.GetRecordAsync(name) ?? throw new InvalidOperationException($"缺少记录 {name}");

    [Fact]
    public void Policy_MissingThreshold_OrReorderedStates_Throws() {
        var missing = LoadDefaultYaml().Replace("  warning_score_max: -1\n", "");
        Assert.Throws<InvalidOperationException>(() => ToolHealthPolicy.Parse(missing, "test"));
        var reordered = LoadDefaultYaml().Replace("  - Healthy\n  - Warning", "  - Warning\n  - Healthy");
        Assert.Throws<InvalidOperationException>(() => ToolHealthPolicy.Parse(reordered, "test"));
    }

    [Fact]
    public async Task Failures_EscalateStates_AndResetReturnsHealthy() {
        var fs = new InMemoryFileSystem();
        await using var monitor = new ToolHealthMonitor(fs, config: new ToolScoreConfig());
        for (var i = 0; i < 3; i++) await monitor.RecordFailureAsync("tool_a", "err");
        await monitor.FlushAsync();
        (await RequireRecordAsync(monitor, "tool_a")).State.Should().Be(ToolHealthState.Warning);

        for (var i = 0; i < 3; i++) await monitor.RecordFailureAsync("tool_a", "err");
        await monitor.FlushAsync();
        (await RequireRecordAsync(monitor, "tool_a")).State.Should().Be(ToolHealthState.Degraded);

        for (var i = 0; i < 4; i++) await monitor.RecordFailureAsync("tool_a", "err");
        await monitor.FlushAsync();
        (await RequireRecordAsync(monitor, "tool_a")).State.Should().Be(ToolHealthState.CircuitOpen);

        await monitor.RecordSuccessAsync("tool_a");
        await monitor.FlushAsync();
        (await RequireRecordAsync(monitor, "tool_a")).State.Should().Be(ToolHealthState.Degraded);

        await monitor.ResetToolAsync("tool_a");
        (await RequireRecordAsync(monitor, "tool_a")).State.Should().Be(ToolHealthState.Healthy);
    }

    [Fact]
    public async Task SuccessAfterFailures_RecoversState() {
        var fs = new InMemoryFileSystem();
        await using var monitor = new ToolHealthMonitor(fs, config: new ToolScoreConfig());
        for (var i = 0; i < 3; i++) await monitor.RecordFailureAsync("tool_b", "err");
        await monitor.FlushAsync();
        await monitor.RecordSuccessAsync("tool_b");
        await monitor.RecordSuccessAsync("tool_b");
        await monitor.FlushAsync();
        var record = await RequireRecordAsync(monitor, "tool_b");
        record.ConsecutiveFailures.Should().Be(0);
        record.State.Should().NotBe(ToolHealthState.CircuitOpen);
    }
}