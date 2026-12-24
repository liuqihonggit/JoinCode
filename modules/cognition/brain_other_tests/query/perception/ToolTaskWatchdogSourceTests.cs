namespace Core.Tests.Query.Perception;

/// <summary>后台任务看门狗 — 超阈值才提示，升级态要求 AI 查证据后决定取消或换工具；只读类可由恢复执行器重启一次。</summary>
public sealed class ToolTaskWatchdogSourceTests {
    private static readonly TimeSpan Suspect = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Escalate = TimeSpan.FromHours(1);

    [Fact]
    public async Task Collect_UnderSuspectThreshold_ReturnsEmpty() {
        var source = CreateSource(Snapshot(TimeSpan.FromMinutes(2)));

        var result = await source.CollectAsync();

        result.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task Collect_SuspectTask_EmitsAdvisoryWithTaskId() {
        var source = CreateSource(Snapshot(TimeSpan.FromMinutes(6)));

        var result = await source.CollectAsync();

        var evt = result.Events.Should().ContainSingle().Subject;
        evt.Text.Should().Contain("tooltask-slow");
        evt.Text.Should().Contain("tool_task_wait");
        evt.Marker.Should().Be("watchdog:tooltask-slow");
        evt.Severity.Should().Be(PerceptionEventSeverity.Advisory);
    }

    [Fact]
    public async Task Collect_EscalatedTask_EmitsMustNotifyWithProcessLockMailboxHint() {
        var source = CreateSource(Snapshot(TimeSpan.FromHours(1.2)));

        var result = await source.CollectAsync();

        var evt = result.Events.Should().ContainSingle().Subject;
        evt.Severity.Should().Be(PerceptionEventSeverity.MustNotify);
        evt.Text.Should().Contain("进程/锁/邮箱/网络");
        evt.Text.Should().Contain("tool_task_cancel");
        evt.Text.Should().Contain("lock=unknown");
        evt.Text.Should().Contain("network=unknown");
    }

    [Fact]
    public async Task Collect_CompletedTask_DoesNotEmit() {
        var source = CreateSource(Snapshot(TimeSpan.FromHours(2), ToolTaskStatus.Completed));

        var result = await source.CollectAsync();

        result.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task Collect_ShellAndMailboxEvidence_IsIncludedInAlert() {
        var now = DateTimeOffset.UtcNow;
        var snapshot = Snapshot(TimeSpan.FromMinutes(10)) with {
            LastProgressAt = now - TimeSpan.FromMinutes(10),
            LastProgress = new ToolProgressData {
                ProgressType = "bash_progress",
                ToolUseId = ToolUseId.From("call-shell"),
                Message = "build output",
                Extra = new Dictionary<string, System.Text.Json.JsonElement> {
                    ["taskId"] = System.Text.Json.JsonSerializer.SerializeToElement("shell-1"),
                },
            },
        };
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([snapshot]);
        var actuator = new Mock<ISystemActuatorRegistry>();
        actuator.Setup(a => a.GetTaskAsync(TaskId.From("shell-1"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SystemActuatorBackgroundTaskInfo {
                TaskId = TaskId.From("shell-1"),
                Command = "npm run build",
                Status = JoinCode.Abstractions.State.TaskExecutionStatus.Running,
                ActiveElapsed = TimeSpan.FromMinutes(9),
                ExitCode = null,
                Stderr = null,
            });
        var mailbox = new Mock<IAgentNotificationQueue>();
        mailbox.Setup(m => m.HasPendingNotifications).Returns(true);
        mailbox.Setup(m => m.PendingCount).Returns(3);
        var source = new ToolTaskWatchdogSource(
            host.Object, Suspect, Escalate, () => now, actuator.Object, mailbox.Object);

        var result = await source.CollectAsync();

        var evt = result.Events.Should().ContainSingle().Subject;
        evt.Text.Should().Contain("shell=Running");
        evt.Text.Should().Contain("agent-mailbox=pending depth=3");
    }

    [Fact]
    public async Task Collect_LockAndNetworkProbes_IncludeEvidence() {
        var now = DateTimeOffset.UtcNow;
        var lockProbe = new Mock<ILockWaitProbe>();
        lockProbe.Setup(p => p.TryGetSnapshot())
            .Returns(new LockWaitEvidence(1, 4, 1, TimeSpan.FromSeconds(7), now));
        var networkProbe = new Mock<INetworkReconnectProbe>();
        networkProbe.Setup(p => p.TryGetSnapshot())
            .Returns(new NetworkReconnectEvidence(3, 1, 2, 0, 1, now));
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([Snapshot(TimeSpan.FromMinutes(10))]);
        var source = new ToolTaskWatchdogSource(
            host.Object, Suspect, Escalate, () => now, lockProbe: lockProbe.Object, networkProbe: networkProbe.Object);

        var result = await source.CollectAsync();

        var evt = result.Events.Should().ContainSingle().Subject;
        evt.Text.Should().Contain("lock=waits:4 timeouts:1 active:1 max:7s");
        evt.Text.Should().Contain("network=attempts:3 ok:1 failed:2 gaveup:0 active:1");
        evt.Text.Should().Contain("agent-mailbox=unknown");
    }

    [Fact]
    public async Task Collect_EscalatedTask_EnqueuesAsyncMailboxNoticeOnce() {
        var now = DateTimeOffset.UtcNow;
        var snapshot = Snapshot(TimeSpan.FromHours(2));
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([snapshot]);
        var mailbox = new Mock<IAgentNotificationQueue>();
        var source = new ToolTaskWatchdogSource(
            host.Object, Suspect, Escalate, () => now, mailbox: mailbox.Object);

        await source.CollectAsync();
        await source.CollectAsync();

        mailbox.Verify(m => m.EnqueueNotice(
            It.IsAny<AgentId?>(), It.IsAny<string>(), "watchdog:tooltask-slow",
            NoticeKind.HardLimit, "tooltask-slow"), Times.Once);
    }

    [Fact]
    public async Task Collect_EscalatedTask_RaisesTicketWithConfirmAndClose() {
        var now = DateTimeOffset.UtcNow;
        var running = Snapshot(TimeSpan.FromHours(2));
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([running]);
        var mailbox = new Mock<IAgentNotificationQueue>();
        string? notice = null;
        mailbox.Setup(m => m.EnqueueNotice(
                It.IsAny<AgentId?>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<NoticeKind>(), It.IsAny<string?>()))
            .Callback<AgentId?, string, string?, NoticeKind, string?>((_, xml, _, _, _) => notice = xml);
        var source = new ToolTaskWatchdogSource(
            host.Object, Suspect, Escalate, () => now, mailbox: mailbox.Object);

        await source.CollectAsync();

        notice.Should().Contain("ticket=\"escalation:tooltask-slow\"");
        var pending = source.TryGetTicket(TaskId.From("tooltask-slow"));
        Assert.NotNull(pending);
        pending.State.Should().Be(ToolTaskEscalationState.AwaitingConfirmation);
        source.TryConfirmTicket(TaskId.From("tooltask-slow"), "cancel").Should().BeTrue();
        source.TryConfirmTicket(TaskId.From("tooltask-slow"), "cancel").Should().BeFalse();
        var confirmed = source.TryGetTicket(TaskId.From("tooltask-slow"));
        Assert.NotNull(confirmed);
        confirmed.State.Should().Be(ToolTaskEscalationState.Confirmed);
        confirmed.ConfirmedAction.Should().Be("cancel");

        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([running with { Status = ToolTaskStatus.Cancelled }]);
        await source.CollectAsync();

        source.TryGetTicket(TaskId.From("tooltask-slow")).Should().BeNull();
    }

    [Fact]
    public async Task Collect_EscalatedReadOnlyTask_AutoRestartsWithExecutor() {
        var now = DateTimeOffset.UtcNow;
        var snapshot = new ToolTaskSnapshot(
            TaskId.From("tooltask-slow"), "read_file", "file", SessionId.From("session"),
            now - TimeSpan.FromHours(2), ToolTaskStatus.Running, TimeSpan.FromHours(2), null, null);
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([snapshot]);
        host.Setup(h => h.TryRestart(TaskId.From("tooltask-slow")))
            .Returns(new ToolTaskHandle(TaskId.From("tooltask-new"), Task.FromResult(new ToolResult())));
        ToolTaskHandle? restartedSeen = null;
        var executor = new ToolTaskRecoveryExecutor(host.Object, 2, (handle, _, _) => restartedSeen = handle);
        var source = new ToolTaskWatchdogSource(
            host.Object, Suspect, Escalate, () => now, recovery: executor);

        var first = await source.CollectAsync();
        var second = await source.CollectAsync();

        first.Events.Should().ContainSingle().Subject.Text
            .Should().Contain("auto-recovery=restarted tooltask-new attempt=2");
        Assert.NotNull(restartedSeen);
        restartedSeen.TaskId.Value.Should().Be("tooltask-new");
        host.Verify(h => h.TryRestart(TaskId.From("tooltask-slow")), Times.Once);
        second.Events.Should().ContainSingle();
    }

    [Fact]
    public async Task Collect_EscalatedWriteTask_NeverAutoRestarts() {
        var now = DateTimeOffset.UtcNow;
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([Snapshot(TimeSpan.FromHours(2))]);
        var executor = new ToolTaskRecoveryExecutor(host.Object, 2);
        var source = new ToolTaskWatchdogSource(
            host.Object, Suspect, Escalate, () => now, recovery: executor);

        var result = await source.CollectAsync();

        host.Verify(h => h.TryRestart(It.IsAny<TaskId>()), Times.Never);
        result.Events.Should().ContainSingle().Subject.Text.Should().Contain("写入/未知类仅建议");
    }

    [Fact]
    public async Task Collect_RecentProgress_DoesNotResetActiveElapsedThreshold() {
        var now = DateTimeOffset.UtcNow;
        var snapshot = Snapshot(Escalate + TimeSpan.FromMinutes(1)) with {
            LastProgressAt = now - TimeSpan.FromSeconds(5),
            ProgressMessage = "still building",
            LastProgress = new ToolProgressData {
                ProgressType = "bash_progress",
                ToolUseId = ToolUseId.From("call-shell"),
                Message = "still building",
            },
        };
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([snapshot]);
        var source = new ToolTaskWatchdogSource(host.Object, Suspect, Escalate, () => now);

        var result = await source.CollectAsync();

        // 阈值口径 = 活跃时长；进度只进证据，不让 shell 每秒心跳把任务刷成永不升级。
        var evt = result.Events.Should().ContainSingle().Subject;
        evt.Severity.Should().Be(PerceptionEventSeverity.MustNotify);
        evt.Text.Should().Contain("progress=bash_progress still building");
    }

    [Fact]
    public async Task Collect_SuspectThenEscalate_UsesDistinctEventIds() {
        var host = new Mock<IToolTaskHost>();
        host.SetupSequence(h => h.List(It.IsAny<SessionId?>()))
            .Returns([Snapshot(TimeSpan.FromMinutes(6))])
            .Returns([Snapshot(TimeSpan.FromHours(1.2))]);
        var source = new ToolTaskWatchdogSource(host.Object, Suspect, Escalate);

        var first = (await source.CollectAsync()).Events.Should().ContainSingle().Subject;
        var second = (await source.CollectAsync()).Events.Should().ContainSingle().Subject;

        first.EventId.Should().Be("watchdog:tooltask-slow");
        second.EventId.Should().Be("watchdog-undelivered:tooltask-slow:Escalated");
        second.EventId.Should().NotBe(first.EventId);
    }

    [Fact]
    public void EscalationStateMachine_FollowsRaiseConfirmClose() {
        var machine = new ToolTaskEscalationStateMachine();
        machine.Phase.Should().Be(ToolTaskEscalationState.None);

        machine.TryTransit(ToolTaskEscalationOperation.Confirm).Should().BeFalse();
        machine.TryTransit(ToolTaskEscalationOperation.Raise).Should().BeTrue();
        machine.Phase.Should().Be(ToolTaskEscalationState.AwaitingConfirmation);
        machine.TryConfirm("cancel").Should().BeTrue();
        machine.Phase.Should().Be(ToolTaskEscalationState.Confirmed);
        machine.ConfirmedAction.Should().Be("cancel");
        machine.TryTransit(ToolTaskEscalationOperation.Close).Should().BeTrue();
        machine.Phase.Should().Be(ToolTaskEscalationState.Closed);
    }

    private static ToolTaskWatchdogSource CreateSource(ToolTaskSnapshot snapshot) {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([snapshot]);
        return new ToolTaskWatchdogSource(host.Object, Suspect, Escalate);
    }

    private static ToolTaskSnapshot Snapshot(TimeSpan elapsed, ToolTaskStatus status = ToolTaskStatus.Running) =>
        new(TaskId.From("tooltask-slow"), "write", "file", SessionId.From("session"),
            DateTimeOffset.UtcNow - elapsed, status, elapsed, null, null);
}