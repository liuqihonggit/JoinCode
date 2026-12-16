namespace Core.Tests.Query.Perception;

/// <summary>
/// HookPerceptionSource / HookFailureSink — 钩子失败只上报一次、转必达事件（ADR 0216）。
/// </summary>
public sealed class HookPerceptionSourceTests {
    [Fact]
    public async Task CollectAsync_MapsFailureToMustDeliverEvent() {
        var sink = new HookFailureSink();
        var record = new HookFailureRecord(
            "exit 1", HookEvent.PreToolUse, HookOutcome.NonBlockingError, "exit code 1", DateTimeOffset.UtcNow);
        sink.Report(record);
        var source = new HookPerceptionSource(sink);

        var result = await source.CollectAsync();

        result.Events.Should().ContainSingle();
        result.Events[0].Severity.Should().Be(PerceptionEventSeverity.MustDeliver);
        result.Events[0].EventId.Should().StartWith("hook-failure:");
        result.Events[0].Text.Should().Contain("钩子").And.Contain("失败");
    }

    [Fact]
    public void HookFailureSink_ReportThenDequeue_RoundTrips() {
        var sink = new HookFailureSink();
        var record = new HookFailureRecord(
            "exit 1", HookEvent.Stop, HookOutcome.Cancelled, null, DateTimeOffset.UtcNow);

        sink.Report(record);

        sink.TryDequeue(out var dequeued).Should().BeTrue();
        dequeued.Should().Be(record);
        sink.TryDequeue(out _).Should().BeFalse();
    }

}