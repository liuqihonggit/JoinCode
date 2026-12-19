namespace Core.Tests.Query.Perception;

/// <summary>看门狗模块化零件（ADR 0227 D6）— 证据探针排序降级、通知投递回退链与 Monitor 注入路径。</summary>
public sealed class ToolTaskWatchdogModularityTests {
    private static readonly TimeSpan Suspect = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Escalate = TimeSpan.FromHours(1);
    private static readonly TimeSpan ScanInterval = TimeSpan.FromMilliseconds(30);

    [Fact]
    public async Task EvidenceCollector_OrdersProbesAndDegradesSingleFailure() {
        var collector = new ToolTaskWatchdogEvidenceCollector([
            new StubProbe("third", 30, "third=3"),
            new StubProbe("first", 10, "first=1"),
            new StubProbe("second", 20, "second=unused", fail: true),
        ]);

        var text = await collector.CollectAsync(Snapshot(TimeSpan.FromMinutes(1)), CancellationToken.None);

        text.Should().Be("证据: first=1; second=error; third=3");
    }

    [Fact]
    public async Task NoticeDispatcher_FallsBackByPriorityUntilHandled() {
        var first = new RecordingSink("first", 10, ToolTaskWatchdogSinkOutcome.Fallback);
        var second = new RecordingSink("second", 20, ToolTaskWatchdogSinkOutcome.Handled);
        var third = new RecordingSink("third", 30, ToolTaskWatchdogSinkOutcome.Handled);
        var dispatcher = new ToolTaskWatchdogNoticeDispatcher([third, second, first]);
        var notice = new ToolTaskWatchdogNotice(
            Snapshot(TimeSpan.FromMinutes(1)), ToolTaskWatchdogNoticeLevel.Suspect, "text", null, ToolTaskRecoveryAction.Inspect);

        await dispatcher.DispatchAsync(notice, CancellationToken.None);

        first.Seen.Should().ContainSingle();
        second.Seen.Should().ContainSingle();
        third.Seen.Should().BeEmpty("Handled 后终止回退链");
    }

    [Fact]
    public async Task Monitor_UsesInjectedEvidenceAndNoticeParts() {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<string?>()))
            .Returns([Snapshot(TimeSpan.FromHours(1.2), toolName: "bash", groupId: "shell")]);
        var probe = new StubProbe("custom", 5, "custom=probe");
        var sink = new RecordingSink("capture", 10, ToolTaskWatchdogSinkOutcome.Handled);
        var monitor = new ToolTaskWatchdogMonitor(
            host.Object, Options(), evidenceProbes: [probe], noticeSinks: [sink]);

        var events = await monitor.ScanEventsAsync();

        var evt = events.Should().ContainSingle().Subject;
        evt.Text.Should().Contain("custom=probe");
        var notice = sink.Seen.Should().ContainSingle().Subject;
        notice.Level.Should().Be(ToolTaskWatchdogNoticeLevel.Escalated);
        notice.TicketId.Should().Be("escalation:tooltask-slow");
        notice.Action.Should().Be(ToolTaskRecoveryAction.Cancel);
    }

    [Fact]
    public async Task Monitor_InjectedRecoveryWithoutCallback_UsesCompletionNotifier() {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<string?>()))
            .Returns([Snapshot(TimeSpan.FromHours(1.2), toolName: "read_file")]);
        host.Setup(h => h.TryRestart("tooltask-slow"))
            .Returns(new ToolTaskHandle("tooltask-new", Task.FromResult(new ToolResult())));
        var waker = new CompletionWaker();
        var monitor = new ToolTaskWatchdogMonitor(
            host.Object, Options() with { EnableAutoRecovery = true }, waker: waker,
            recovery: new ToolTaskRecoveryExecutor(host.Object));

        await monitor.ScanEventsAsync();

        host.Verify(h => h.TryRestart("tooltask-slow"), Times.Once);
        await waker.Completed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        waker.Calls.Should().Contain(WakeReason.BackgroundTaskCompleted)
            .And.Contain(WakeReason.ToolHardLimit);
    }

    private static ToolTaskWatchdogOptions Options() => new(Suspect, Escalate, ScanInterval);

    private static ToolTaskSnapshot Snapshot(TimeSpan elapsed, string toolName = "write", string groupId = "file") =>
        new("tooltask-slow", toolName, groupId, "session-a",
            DateTimeOffset.UtcNow - elapsed, ToolTaskStatus.Running, elapsed, null, null);

    private sealed class StubProbe(string name, int order, string? text, bool fail = false) : IToolTaskWatchdogEvidenceProbe {
        public string Name => name;
        public int Order => order;
        public Task<string?> CollectAsync(ToolTaskSnapshot snapshot, CancellationToken cancellationToken) =>
            fail
                ? Task.FromException<string?>(new InvalidOperationException("probe boom"))
                : Task.FromResult(text);
    }

    private sealed class RecordingSink(string name, int priority, ToolTaskWatchdogSinkOutcome outcome) : IToolTaskWatchdogNoticeSink {
        public List<ToolTaskWatchdogNotice> Seen { get; } = [];
        public string Name => name;
        public int Priority => priority;

        public Task<ToolTaskWatchdogSinkOutcome> TryDeliverAsync(
            ToolTaskWatchdogNotice notice, CancellationToken cancellationToken) {
            Seen.Add(notice);
            return Task.FromResult(outcome);
        }
    }

    private sealed class CompletionWaker : IAgentWaker {
        public ConcurrentQueue<WakeReason> Calls { get; } = new();
        public TaskCompletionSource<bool> Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<WakeOutcome> WakeAsync(
            string sessionId, WakeReason reason, string text, CancellationToken ct = default) {
            Calls.Enqueue(reason);
            if (reason is WakeReason.BackgroundTaskCompleted)
                Completed.TrySetResult(true);
            return Task.FromResult(WakeOutcome.StartedTurn);
        }

        public AgentWakeStats GetStats() => new(Calls.Count, 0, 0, 0, 0);
    }
}