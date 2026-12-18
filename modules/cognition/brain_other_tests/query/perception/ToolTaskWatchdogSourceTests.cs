namespace Core.Tests.Query.Perception;

/// <summary>后台任务看门狗 — 超阈值才提示，升级态要求 AI 查证据后决定取消或换工具。</summary>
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
                ToolUseId = "call-shell",
                Message = "build output",
                Extra = new Dictionary<string, System.Text.Json.JsonElement> {
                    ["taskId"] = System.Text.Json.JsonSerializer.SerializeToElement("shell-1"),
                },
            },
        };
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<string?>())).Returns([snapshot]);
        var actuator = new Mock<ISystemActuatorRegistry>();
        actuator.Setup(a => a.GetTaskAsync("shell-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SystemActuatorBackgroundTaskInfo {
                TaskId = "shell-1",
                Command = "npm run build",
                Status = JoinCode.Abstractions.State.TaskExecutionStatus.Running,
                ActiveElapsed = TimeSpan.FromMinutes(9),
                ExitCode = null,
                Stderr = null,
            });
        var mailbox = new Mock<IAgentNotificationQueue>();
        mailbox.Setup(m => m.HasPendingNotifications).Returns(true);
        var source = new ToolTaskWatchdogSource(
            host.Object, Suspect, Escalate, () => now, actuator.Object, mailbox.Object);

        var result = await source.CollectAsync();

        var evt = result.Events.Should().ContainSingle().Subject;
        evt.Text.Should().Contain("shell=Running");
        evt.Text.Should().Contain("agent-mailbox=pending");
    }

    [Fact]
    public async Task Collect_EscalatedTask_EnqueuesAsyncMailboxNoticeOnce() {
        var now = DateTimeOffset.UtcNow;
        var snapshot = Snapshot(TimeSpan.FromHours(2));
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<string?>())).Returns([snapshot]);
        var mailbox = new Mock<IAgentNotificationQueue>();
        var source = new ToolTaskWatchdogSource(
            host.Object, Suspect, Escalate, () => now, mailbox: mailbox.Object);

        await source.CollectAsync();
        await source.CollectAsync();

        mailbox.Verify(m => m.EnqueueNotice(
            It.IsAny<string?>(), It.IsAny<string>(), "watchdog:tooltask-slow",
            NoticeKind.HardLimit, "tooltask-slow"), Times.Once);
    }

    [Fact]
    public async Task Collect_RecentProgress_ResetsStallTimer() {
        var now = DateTimeOffset.UtcNow;
        var snapshot = Snapshot(TimeSpan.FromMinutes(10)) with {
            LastProgressAt = now - TimeSpan.FromMinutes(1),
        };
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<string?>())).Returns([snapshot]);
        var source = new ToolTaskWatchdogSource(host.Object, Suspect, Escalate, () => now);

        var result = await source.CollectAsync();

        result.Events.Should().BeEmpty();
    }

    private static ToolTaskWatchdogSource CreateSource(ToolTaskSnapshot snapshot) {
        var host = new Mock<IToolTaskHost>();
        host.Setup(h => h.List(It.IsAny<string?>())).Returns([snapshot]);
        return new ToolTaskWatchdogSource(host.Object, Suspect, Escalate);
    }

    private static ToolTaskSnapshot Snapshot(TimeSpan elapsed, ToolTaskStatus status = ToolTaskStatus.Running) =>
        new("tooltask-slow", "write", "file", "session",
            DateTimeOffset.UtcNow - elapsed, status, elapsed, null, null);
}