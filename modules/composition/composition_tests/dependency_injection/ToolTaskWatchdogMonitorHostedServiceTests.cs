namespace Core.Tests.DependencyInjection;

/// <summary>会话级看门狗托管服务（ADR 0227）— 启动循环、收尾按会话 CancelSession、清状态与幂等。</summary>
public sealed class ToolTaskWatchdogMonitorHostedServiceTests {
    [Fact]
    public async Task Start_StartsResidentLoop_And_Stop_CancelsEachSessionOnce() {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([
            Snapshot(TaskId.From("tooltask-a1"), SessionId.From("session-a")),
            Snapshot(TaskId.From("tooltask-a2"), SessionId.From("session-a")),
            Snapshot(TaskId.From("tooltask-b1"), SessionId.From("session-b")),
        ]);
        host.Setup(h => h.CancelSession(It.IsAny<SessionId>())).Returns(1);
        var waker = new RecordingWaker();
        var monitor = new Core.Query.Perception.ToolTaskWatchdogMonitor(
            host.Object, Options(), waker: waker);
        using var service = new ToolTaskWatchdogMonitorHostedService(monitor, host.Object);

        await service.StartAsync(CancellationToken.None);
        var reason = await waker.FirstWake.Task.WaitAsync(TimeSpan.FromSeconds(3));
        reason.Should().Be(WakeReason.ToolWarning);

        await service.StopAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);

        host.Verify(h => h.CancelSession(SessionId.From("session-a")), Times.Once);
        host.Verify(h => h.CancelSession(SessionId.From("session-b")), Times.Once);
        monitor.TryGetStatus(TaskId.From("tooltask-a1")).Should().BeNull("宿主收尾清空监控状态");
        monitor.TryGetStatus(TaskId.From("tooltask-b1")).Should().BeNull();
    }

    [Fact]
    public void Dispose_AlsoCancelsSessionsAndIsIdempotent() {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([Snapshot(TaskId.From("tooltask-d1"), SessionId.From("session-d"))]);
        var monitor = new Core.Query.Perception.ToolTaskWatchdogMonitor(host.Object, Options());
        var service = new ToolTaskWatchdogMonitorHostedService(monitor, host.Object);

        service.Dispose();
        service.Dispose();

        host.Verify(h => h.CancelSession(SessionId.From("session-d")), Times.Once);
    }

    private static Core.Query.Perception.ToolTaskWatchdogOptions Options() => new(
        TimeSpan.FromMinutes(5), TimeSpan.FromHours(1), TimeSpan.FromMilliseconds(30));

    private static ToolTaskSnapshot Snapshot(TaskId taskId, SessionId sessionId) =>
        new(taskId, "write", "file", sessionId,
            DateTimeOffset.UtcNow - TimeSpan.FromMinutes(10), ToolTaskStatus.Running, TimeSpan.FromMinutes(10), null, null);

    private sealed class RecordingWaker : IAgentWaker {
        private readonly ConcurrentQueue<(SessionId SessionId, WakeReason Reason, string Text)> _calls = new();

        public TaskCompletionSource<WakeReason> FirstWake { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<(SessionId SessionId, WakeReason Reason, string Text)> Calls => _calls.ToArray();

        public Task<WakeOutcome> WakeAsync(SessionId sessionId, WakeReason reason, string text, CancellationToken ct = default) {
            _calls.Enqueue((sessionId, reason, text));
            FirstWake.TrySetResult(reason);
            return Task.FromResult(WakeOutcome.StartedTurn);
        }

        public AgentWakeStats GetStats() => new(_calls.Count, 0, 0, 0, 0);
    }
}