namespace Core.Tests.Query.Perception;

/// <summary>长任务自检 — 只在跨过小时边界时泵送，并带稳定压缩标记。</summary>
public sealed class LongTaskPumpSourceTests {
    [Fact]
    public async Task Collect_BeforeInterval_ReturnsEmpty() {
        var elapsed = TimeSpan.FromMinutes(59);
        var source = new LongTaskPumpSource(() => elapsed, TimeSpan.FromHours(1));

        var result = await source.CollectAsync();

        result.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task Collect_AfterInterval_EmitsGoalReviewStopSignal() {
        var elapsed = TimeSpan.FromMinutes(61);
        var source = new LongTaskPumpSource(() => elapsed, TimeSpan.FromHours(1));

        var result = await source.CollectAsync();

        var evt = result.Events.Should().ContainSingle().Subject;
        evt.Marker.Should().Be(LongTaskPumpSource.Marker);
        evt.Text.Should().Contain("目标复核");
        evt.Text.Should().Contain("立即停手");
        evt.Text.Should().Contain("等待用户指示");
        evt.Text.Should().Contain("1 小时 1 分钟");
        evt.Text.Should().Contain("二分");
    }

    [Fact]
    public async Task Collect_MultipleHours_EmitsOneCurrentReminder() {
        var elapsed = TimeSpan.FromHours(3.5);
        var source = new LongTaskPumpSource(() => elapsed, TimeSpan.FromHours(1));

        var result = await source.CollectAsync();
        var later = await source.CollectAsync();

        result.Events.Should().ContainSingle();
        later.Events.Should().BeEmpty();
        result.Events[0].Text.Should().Contain("3 小时");
    }
}