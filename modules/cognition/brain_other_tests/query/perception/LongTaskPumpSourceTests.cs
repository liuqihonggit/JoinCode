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
    public async Task Collect_AfterInterval_EmitsHonestReportReminder() {
        var elapsed = TimeSpan.FromMinutes(61);
        var source = new LongTaskPumpSource(() => elapsed, TimeSpan.FromHours(1));

        var result = await source.CollectAsync();

        var evt = result.Events.Should().ContainSingle().Subject;
        evt.Marker.Should().Be(LongTaskPumpSource.Marker);
        evt.Text.Should().Contain("诚实汇报");
        evt.Text.Should().Contain("写进记忆");
        evt.Text.Should().Contain("回溯一次历史");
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