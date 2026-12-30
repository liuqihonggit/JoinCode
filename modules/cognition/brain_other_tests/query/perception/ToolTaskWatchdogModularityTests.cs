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
    public void NoticeSinkData_Default_LoadsYamlChainAndPriorities() {
        var data = WatchdogNoticeSinkData.Default;

        data.Chain.Should().Equal("agent-waker", "mailbox");
        data.Priorities["agent-waker"].Should().Be(10);
        data.Priorities["mailbox"].Should().Be(20);
    }

    [Fact]
    public void NoticeSinkData_Parse_InvalidConfigs_FailFast() {
        var valid = "schema_version: 1\nnotice_chain:\n  - name: agent-waker\n    priority: 10\n  - name: mailbox\n    priority: 20\n";
        var cases = new[] {
            valid.Replace("schema_version: 1", "schema_version: 2"),
            valid.Replace("  - name: mailbox\n    priority: 20\n", "").Replace("  - name: agent-waker\n    priority: 10\n", ""),
            valid.Replace("  - name: mailbox", "  - name: unknown"),
            valid.Replace("    priority: 20", "    priority: -1"),
            valid.Replace("    priority: 20\n", ""),
            valid.Replace("  - name: mailbox\n    priority: 20", "  - name: mailbox\n    priority: 20\n    extra: true"),
            valid.Replace("  - name: mailbox\n    priority: 20\n", "  - name: agent-waker\n    priority: 30\n"),
        };
        foreach (var yaml in cases) {
            Action act = () => WatchdogNoticeSinkData.Parse(yaml, "test");
            act.Should().Throw<InvalidOperationException>();
        }
    }

    [Fact]
    public async Task NoticeDispatcher_ConfiguredChainOrder_OverridesSinkPriorities() {
        var data = WatchdogNoticeSinkData.Parse(
            "schema_version: 1\nnotice_chain:\n  - name: mailbox\n    priority: 1\n  - name: agent-waker\n    priority: 99\n", "test");
        var wakerSink = new RecordingSink("agent-waker", 10, ToolTaskWatchdogSinkOutcome.Handled);
        var mailboxSink = new RecordingSink("mailbox", 20, ToolTaskWatchdogSinkOutcome.Fallback);
        var dispatcher = new ToolTaskWatchdogNoticeDispatcher([wakerSink, mailboxSink], data);
        var notice = Notice(ToolTaskWatchdogNoticeLevel.Suspect);

        var result = await dispatcher.DispatchWithTraceAsync(notice, CancellationToken.None);

        mailboxSink.Seen.Should().ContainSingle();
        wakerSink.Seen.Should().ContainSingle();
        result.Outcome.Should().Be("delivered");
        result.DeliveredBy.Should().Be("agent-waker");
        result.Attempts.Select(a => a.Sink).Should().Equal("mailbox", "agent-waker");
        result.Attempts.Select(a => a.Outcome).Should().Equal("fallback", "handled");
    }

    [Fact]
    public async Task NoticeDispatcher_Exhausted_ReturnsTraceAndEmitsDiagnostic() {
        var events = new ConcurrentQueue<string>();
        void Handler(object? sender, string line) => events.Enqueue(line);
        JoinCode.Abstractions.Utils.Diagnostics.Diag.DiagnosticLineWritten += Handler;
        try {
            var dispatcher = new ToolTaskWatchdogNoticeDispatcher([
                new RecordingSink("first", 10, ToolTaskWatchdogSinkOutcome.Fallback),
                new RecordingSink("second", 20, ToolTaskWatchdogSinkOutcome.Fallback),
            ]);

            var result = await dispatcher.DispatchWithTraceAsync(Notice(ToolTaskWatchdogNoticeLevel.Escalated), CancellationToken.None);

            result.Outcome.Should().Be("exhausted");
            result.DeliveredBy.Should().BeNull();
            result.Attempts.Should().HaveCount(2);
            events.Should().Contain(line => line.Contains("[WATCHDOG] notice exhausted", StringComparison.Ordinal)
                && line.Contains("first:fallback", StringComparison.Ordinal));
        } finally {
            JoinCode.Abstractions.Utils.Diagnostics.Diag.DiagnosticLineWritten -= Handler;
        }
    }

    [Fact]
    public async Task NoticeDispatcher_SinkThrows_RecordsFailedAttemptAndContinues() {
        var dispatcher = new ToolTaskWatchdogNoticeDispatcher([
            new ThrowingSink("broken", 5),
            new RecordingSink("next", 10, ToolTaskWatchdogSinkOutcome.Handled),
        ]);

        var result = await dispatcher.DispatchWithTraceAsync(Notice(ToolTaskWatchdogNoticeLevel.Escalated), CancellationToken.None);

        result.Outcome.Should().Be("delivered");
        result.DeliveredBy.Should().Be("next");
        result.Attempts[0].Outcome.Should().Be("failed");
        result.Attempts[0].Reason.Should().Contain("InvalidOperationException");
    }

    [Fact]
    public async Task NoticeDispatcher_DefaultWithoutParts_EscalatedExhaustsInsteadOfFalseSuccess() {
        var dispatcher = ToolTaskWatchdogNoticeDispatcher.CreateDefault(null, null);

        var result = await dispatcher.DispatchWithTraceAsync(Notice(ToolTaskWatchdogNoticeLevel.Escalated), CancellationToken.None);

        result.Outcome.Should().Be("exhausted");
        result.Attempts.Select(a => $"{a.Sink}:{a.Outcome}").Should().Equal("agent-waker:fallback", "mailbox:fallback");
    }

    [Fact]
    public void NoticeDispatcher_DuplicateSinkName_Throws() {
        Action act = () => new ToolTaskWatchdogNoticeDispatcher([
            new RecordingSink("dup", 10, ToolTaskWatchdogSinkOutcome.Handled),
            new RecordingSink("dup", 20, ToolTaskWatchdogSinkOutcome.Handled),
        ]);

        act.Should().Throw<InvalidOperationException>().WithMessage("*dup*");
    }

    [Fact]
    public async Task Monitor_UsesInjectedEvidenceAndNoticeParts() {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>()))
            .Returns([Snapshot(TimeSpan.FromHours(1.2), toolName: "bash", groupId: "shell")]);
        var probe = new StubProbe("custom", 5, "custom=probe");
        var sink = new RecordingSink("capture", 10, ToolTaskWatchdogSinkOutcome.Handled);
        var monitor = new ToolTaskWatchdogMonitor(
            host.Object, Options(), evidenceProbes: [probe], noticeSinks: [sink]);

        var events = await monitor.ScanEventsAsync();

        var evt = events.Should().ContainSingle().Subject;
        evt.EventId.Should().Be("watchdog-escalated:tooltask-slow", "成功投递不产生未送达兜底事件");
        evt.Text.Should().Contain("custom=probe");
        var notice = sink.Seen.Should().ContainSingle().Subject;
        notice.Level.Should().Be(ToolTaskWatchdogNoticeLevel.Escalated);
        notice.TicketId.Should().Be(TicketId.From("escalation:tooltask-slow"));
        notice.Action.Should().Be(ToolTaskRecoveryAction.Cancel);
    }

    [Fact]
    public async Task Monitor_InjectedRecoveryWithoutCallback_UsesCompletionNotifier() {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>()))
            .Returns([Snapshot(TimeSpan.FromHours(1.2), toolName: "read_file")]);
        host.Setup(h => h.TryRestart(TaskId.From("tooltask-slow")))
            .Returns(new ToolTaskHandle(TaskId.From("tooltask-new"), Task.FromResult(new ToolResult())));
        var waker = new CompletionWaker();
        var monitor = new ToolTaskWatchdogMonitor(
            host.Object, Options() with { EnableAutoRecovery = true }, waker: waker,
            recovery: new ToolTaskRecoveryExecutor(host.Object));

        await monitor.ScanEventsAsync();

        host.Verify(h => h.TryRestart(TaskId.From("tooltask-slow")), Times.Once);
        await waker.Completed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        waker.Calls.Should().Contain(WakeReason.BackgroundTaskCompleted)
            .And.Contain(WakeReason.ToolHardLimit);
    }

    [Fact]
    public async Task Monitor_NoticeExhausted_StepProjectionReceivesUndeliveredMustNotify() {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([Snapshot(TimeSpan.FromMinutes(6))]);
        var monitor = new ToolTaskWatchdogMonitor(host.Object, Options(), noticeSinks: [
            new RecordingSink("first", 10, ToolTaskWatchdogSinkOutcome.Fallback),
            new RecordingSink("second", 20, ToolTaskWatchdogSinkOutcome.Fallback),
        ]);

        var background = await monitor.ScanEventsAsync();
        var projected = await new ToolTaskWatchdogSource(monitor).CollectAsync();

        background.Should().ContainSingle().Which.EventId.Should().Be("watchdog-undelivered:tooltask-slow:Suspect");
        var evt = projected.Events.Should().ContainSingle().Subject;
        evt.EventId.Should().Be("watchdog-undelivered:tooltask-slow:Suspect");
        evt.Marker.Should().Be(evt.EventId);
        evt.Severity.Should().Be(PerceptionEventSeverity.MustNotify);
        evt.Text.Should().Contain("通知链仍未送达")
            .And.Contain("attempts=[first:fallback,second:fallback]")
            .And.Contain("已转入步首必达投影")
            .And.Contain("后台任务 tooltask-slow（write）");
    }

    [Fact]
    public async Task Monitor_UndeliveredNotice_UpgradesAndClearsOnTerminal() {
        var host = new Mock<IToolTaskHost>();
        host.SetupSequence(h => h.List(It.IsAny<SessionId?>()))
            .Returns([Snapshot(TimeSpan.FromMinutes(6))])
            .Returns([Snapshot(TimeSpan.FromHours(1.2))])
            .Returns([Snapshot(TimeSpan.FromHours(1.2), ToolTaskStatus.Cancelled)]);
        var monitor = new ToolTaskWatchdogMonitor(host.Object, Options(), noticeSinks: [
            new RecordingSink("dead", 10, ToolTaskWatchdogSinkOutcome.Fallback),
        ]);

        var suspect = await monitor.ScanEventsAsync();
        var escalated = await monitor.ScanEventsAsync();
        var terminal = await monitor.ScanEventsAsync();

        suspect.Should().ContainSingle().Which.EventId.Should().Be("watchdog-undelivered:tooltask-slow:Suspect");
        var escalatedEvent = escalated.Should().ContainSingle().Subject;
        escalatedEvent.EventId.Should().Be("watchdog-undelivered:tooltask-slow:Escalated");
        escalatedEvent.Text.Should().Contain("Escalated").And.Contain("dead:fallback");
        terminal.Should().BeEmpty("终态关单后未送达台账一并清理");
    }

    private static ToolTaskWatchdogNotice Notice(ToolTaskWatchdogNoticeLevel level) =>
        new(Snapshot(TimeSpan.FromMinutes(1)), level, "text", level is ToolTaskWatchdogNoticeLevel.Escalated ? TicketId.From("ticket") : (TicketId?)null,
            ToolTaskRecoveryAction.Inspect);

    private static ToolTaskWatchdogOptions Options() => new(Suspect, Escalate, ScanInterval);

    private static ToolTaskSnapshot Snapshot(
        TimeSpan elapsed, ToolTaskStatus status = ToolTaskStatus.Running, string toolName = "write", string groupId = "file") =>
        new(TaskId.From("tooltask-slow"), toolName, groupId, SessionId.From("session-a"),
            DateTimeOffset.UtcNow - elapsed, status, elapsed, null, null);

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

    private sealed class ThrowingSink(string name, int priority) : IToolTaskWatchdogNoticeSink {
        public string Name => name;
        public int Priority => priority;
        public Task<ToolTaskWatchdogSinkOutcome> TryDeliverAsync(
            ToolTaskWatchdogNotice notice, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("sink boom");
    }

    private sealed class CompletionWaker : IAgentWaker {
        public ConcurrentQueue<WakeReason> Calls { get; } = new();
        public TaskCompletionSource<bool> Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<WakeOutcome> WakeAsync(
            SessionId sessionId, WakeReason reason, string text, CancellationToken ct = default) {
            Calls.Enqueue(reason);
            if (reason is WakeReason.BackgroundTaskCompleted)
                Completed.TrySetResult(true);
            return Task.FromResult(WakeOutcome.StartedTurn);
        }

        public AgentWakeStats GetStats() => new(Calls.Count, 0, 0, 0, 0);
    }
}