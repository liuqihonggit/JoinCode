namespace Core.Tests.Query.Perception;

/// <summary>会话级常驻看门狗监控（ADR 0227）— 跨扫描状态/票据、首次主动唤醒、空闲循环、终态关单与只读恢复。</summary>
public sealed class ToolTaskWatchdogMonitorTests {
    private static readonly TimeSpan Suspect = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Escalate = TimeSpan.FromHours(1);
    private static readonly TimeSpan ScanInterval = TimeSpan.FromMilliseconds(30);

    [Fact]
    public async Task Scan_SuspectThenEscalate_WakesOncePerTransitionAndTicketPersists() {
        var host = new Mock<IToolTaskHost>();
        host.SetupSequence(h => h.List(It.IsAny<SessionId?>()))
            .Returns([Snapshot(TimeSpan.FromMinutes(6))])
            .Returns([Snapshot(TimeSpan.FromMinutes(6))])
            .Returns([Snapshot(TimeSpan.FromHours(1.2))])
            .Returns([Snapshot(TimeSpan.FromHours(1.2))]);
        var waker = new RecordingWaker();
        var monitor = CreateMonitor(host.Object, waker);

        await monitor.ScanEventsAsync();
        await monitor.ScanEventsAsync();
        waker.Calls.Should().ContainSingle().Which.Reason.Should().Be(WakeReason.ToolWarning);
        var suspectStatus = monitor.TryGetStatus(TaskId.From("tooltask-slow"));
        Assert.NotNull(suspectStatus);
        suspectStatus.Health.Should().Be(ToolTaskHealthState.Diagnosing);
        monitor.TryGetTicket(TaskId.From("tooltask-slow")).Should().BeNull();

        await monitor.ScanEventsAsync();
        await monitor.ScanEventsAsync();
        waker.Calls.Should().HaveCount(2);
        waker.Calls.Last().Reason.Should().Be(WakeReason.ToolHardLimit);
        var ticket = monitor.TryGetTicket(TaskId.From("tooltask-slow"));
        Assert.NotNull(ticket);
        ticket.State.Should().Be(ToolTaskEscalationState.AwaitingConfirmation);

        monitor.TryConfirmTicket(TaskId.From("tooltask-slow"), "cancel").Should().BeTrue();
        monitor.TryConfirmTicket(TaskId.From("tooltask-slow"), "cancel").Should().BeFalse("票据确认后不可重复确认");
        var confirmed = monitor.TryGetTicket(TaskId.From("tooltask-slow"));
        Assert.NotNull(confirmed);
        confirmed.ConfirmedAction.Should().Be("cancel");
    }

    [Fact]
    public async Task Start_Loop_ProactivelyWakesIdleSessionWithoutQuery() {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([Snapshot(TimeSpan.FromMinutes(6))]);
        var waker = new RecordingWaker();
        var monitor = CreateMonitor(host.Object, waker);

        monitor.Start();
        var reason = await waker.FirstWake.Task.WaitAsync(TimeSpan.FromSeconds(3));

        reason.Should().Be(WakeReason.ToolWarning);
        waker.Calls.Should().ContainSingle().Which.SessionId.Should().Be(SessionId.From("session-a"));
        await monitor.StopAsync();
        await monitor.StopAsync();
        waker.Calls.Should().ContainSingle("重复扫描不重复唤醒，StopAsync 幂等");
    }

    [Fact]
    public async Task TerminalTask_ClosesTicketAndClearsWatchdogState() {
        var host = new Mock<IToolTaskHost>();
        host.SetupSequence(h => h.List(It.IsAny<SessionId?>()))
            .Returns([Snapshot(TimeSpan.FromHours(1.2))])
            .Returns([Snapshot(TimeSpan.FromHours(1.2), ToolTaskStatus.Cancelled)]);
        var monitor = CreateMonitor(host.Object, new RecordingWaker());

        await monitor.ScanEventsAsync();
        monitor.TryGetTicket(TaskId.From("tooltask-slow")).Should().NotBeNull();

        await monitor.ScanEventsAsync();
        monitor.TryGetTicket(TaskId.From("tooltask-slow")).Should().BeNull();
        monitor.TryGetStatus(TaskId.From("tooltask-slow")).Should().BeNull();
        monitor.TryConfirmTicket(TaskId.From("tooltask-slow"), "cancel").Should().BeFalse();
    }

    [Fact]
    public async Task SourceProjection_SharesResidentMonitorAcrossQueries() {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([Snapshot(TimeSpan.FromHours(1.2))]);
        var waker = new RecordingWaker();
        var monitor = CreateMonitor(host.Object, waker);
        var firstQuery = new ToolTaskWatchdogSource(monitor);
        var secondQuery = new ToolTaskWatchdogSource(monitor);

        var first = await firstQuery.CollectAsync();
        var second = await secondQuery.CollectAsync();

        first.Events.Should().ContainSingle().Subject.Severity.Should().Be(PerceptionEventSeverity.MustNotify);
        second.Events.Should().ContainSingle().Subject.Severity.Should().Be(PerceptionEventSeverity.MustNotify);
        secondQuery.TryGetTicket(TaskId.From("tooltask-slow")).Should().NotBeNull("票据随常驻监控跨查询存活");
        waker.Calls.Should().ContainSingle("同一任务升级只唤醒一次");
    }

    [Fact]
    public async Task Escalated_WhenWakeHasNoTarget_EnqueuesHardLimitNotice() {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([Snapshot(TimeSpan.FromHours(1.2))]);
        var waker = new RecordingWaker { Outcome = WakeOutcome.NoTarget };
        var queue = new RecordingQueue();
        var monitor = new ToolTaskWatchdogMonitor(
            host.Object, Options(), waker: waker, mailbox: queue);

        await monitor.ScanEventsAsync();

        var notice = queue.Notices.Should().ContainSingle().Subject;
        notice.Kind.Should().Be(NoticeKind.HardLimit);
        notice.Key.Should().Be("watchdog:tooltask-slow");
        notice.Xml.Should().Contain("allowed=\"cancel,wait,retry,switch_tool\"");
    }

    [Fact]
    public async Task AutoRecovery_RestartsReadOnlyTaskOnceAndWakesCompletion() {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([Snapshot(TimeSpan.FromHours(1.2), toolName: "read_file")]);
        host.Setup(h => h.TryRestart(TaskId.From("tooltask-slow")))
            .Returns(new ToolTaskHandle(TaskId.From("tooltask-new"), Task.FromResult(Text("recovered"))));
        var waker = new RecordingWaker();
        var options = Options() with { EnableAutoRecovery = true, RecoveryMaxAttempts = 2 };
        var monitor = new ToolTaskWatchdogMonitor(host.Object, options, waker: waker);

        await monitor.ScanEventsAsync();
        await monitor.ScanEventsAsync();

        host.Verify(h => h.TryRestart(TaskId.From("tooltask-slow")), Times.Once);
        var status = monitor.TryGetStatus(TaskId.From("tooltask-slow"));
        Assert.NotNull(status);
        status.RecoveryNote.Should().Contain("auto-recovery=restarted tooltask-new");
        await WaitUntilAsync(() => waker.Calls.Any(c => c.Reason == WakeReason.BackgroundTaskCompleted));
        waker.Calls.Should().Contain(c => c.Reason == WakeReason.BackgroundTaskCompleted && c.Text.Contains("tooltask-new"));
    }

    private static ToolTaskWatchdogMonitor CreateMonitor(IToolTaskHost host, IAgentWaker waker) =>
        new(host, Options(), waker: waker);

    private static ToolTaskWatchdogOptions Options() =>
        new(Suspect, Escalate, ScanInterval);

    private static ToolResult Text(string value) =>
        new() { Content = [new() { Type = ToolContentType.Text, Text = value }] };

    private static ToolTaskSnapshot Snapshot(
        TimeSpan elapsed, ToolTaskStatus status = ToolTaskStatus.Running, string toolName = "write") =>
        new(TaskId.From("tooltask-slow"), toolName, "file", SessionId.From("session-a"),
            DateTimeOffset.UtcNow - elapsed, status, elapsed, null, null);

    private static async Task WaitUntilAsync(Func<bool> condition) {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(3);
        while (!condition()) {
            if (DateTimeOffset.UtcNow >= deadline)
                throw new TimeoutException("等待条件超时");
            await Task.Delay(15);
        }
    }

    private sealed class RecordingWaker : IAgentWaker {
        private readonly ConcurrentQueue<(SessionId SessionId, WakeReason Reason, string Text)> _calls = new();

        public WakeOutcome Outcome { get; set; } = WakeOutcome.StartedTurn;
        public TaskCompletionSource<WakeReason> FirstWake { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<(SessionId SessionId, WakeReason Reason, string Text)> Calls => _calls.ToArray();

        public Task<WakeOutcome> WakeAsync(SessionId sessionId, WakeReason reason, string text, CancellationToken ct = default) {
            _calls.Enqueue((sessionId, reason, text));
            FirstWake.TrySetResult(reason);
            return Task.FromResult(Outcome);
        }

        public AgentWakeStats GetStats() => new(_calls.Count, 0, 0, 0, 0);
    }

    private sealed class RecordingQueue : IAgentNotificationQueue {
        private readonly ConcurrentQueue<(string? Key, NoticeKind Kind, string Xml)> _notices = new();

        public IReadOnlyList<(string? Key, NoticeKind Kind, string Xml)> Notices => _notices.ToArray();
        public bool HasPendingNotifications => !_notices.IsEmpty;
        public int PendingCount => _notices.Count;

        public void Enqueue(AgentId? parentAgentId, string notificationXml) { }

        public void EnqueueNotice(AgentId? parentAgentId, string notificationXml, string? key, NoticeKind kind, string? handle = null) =>
            _notices.Enqueue((key, kind, notificationXml));

        public IReadOnlyList<QueuedNotification> DequeueAll(AgentId? currentAgentId = null) => [];
    }
}