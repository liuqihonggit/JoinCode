namespace Core.Tests.DependencyInjection;

/// <summary>
/// DSG058 真机级验收 — 真实子进程 + 真实生命周期表 + 真实通知队列/通知器：
/// 超时告警是"断言"，完成是"事实"；同一轮排空时只应剩完成一条。
/// <para>
/// 这里刻意不走模型：验收的是消息链本身（告警入队 → 完成入队 → drain 压实），
/// 模型侧行为由摘要/闸门单测覆盖。使用真实 <c>pwsh</c> 子进程，确保 PID 生命周期与生产一致。
/// </para>
/// </summary>
public sealed class BackgroundProjectionAcceptanceTests {
    [Fact]
    public async Task WarningThenCompletion_RealProcess_DeliversOnlyCompletion() {
        await using var queue = new AgentNotificationQueue();
        var map = new SessionToolMap();
        var notifier = new ToolTimeoutNotifier(
            new SteerInputMailbox(), waker: new RunningWaker(), notifications: queue);

        using var process = StartSleep();
        var key = $"bash#{process.Id}";
        map.Register(Lifecycle(key, process.Id));
        var info = new ToolTimeoutInfo(
            "bash", process.Id, AgentId.From("agent-acc"),
            TimeSpan.FromSeconds(31), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5)) {
            SessionId = SessionId.From("s-acc"),
            InstanceId = key,
        };

        var receipt = await notifier.NotifyWarningAsync(info);
        receipt.Should().Be(ToolNoticeReceipt.Delivered, "会话在跑时告警必须入队（不能被冷却吞掉）");
        queue.HasPendingNotifications.Should().BeTrue();

        await process.WaitForExitAsync();
        map.Unregister(key);

        // 完成事实带任务句柄入队（与 SystemActuatorRegistry 生产路径同形）。
        queue.EnqueueNotice(
            AgentId.From("agent-acc"),
            "<task-notification><status>completed</status></task-notification>",
            "task:local_bash_acc", NoticeKind.Fact, "local_bash_acc");

        var pending = queue.DequeueAll(AgentId.From("agent-acc"));
        pending.Should().HaveCount(2, "两条通道的键不同（pid / task），结构压实压不掉，必须由 drain 复核兜底");

        var running = await new BackgroundStatusDigestProvider(toolMap: map).GetRunningHandlesAsync();
        running.Should().NotBeNull("探测成功时返回集合；null 才表示未知");
        var delivered = NotificationCompaction.DropStaleAssertions(pending, running);

        delivered.Should().ContainSingle("进程已退出，'它还在跑' 已不成立，只应投递完成");
        delivered[0].Kind.Should().Be(NoticeKind.Fact);
        delivered[0].Xml.Should().Contain("completed");
    }

    [Fact]
    public async Task WarningWhileProcessStillRunning_IsDelivered() {
        await using var queue = new AgentNotificationQueue();
        var map = new SessionToolMap();
        var notifier = new ToolTimeoutNotifier(
            new SteerInputMailbox(), waker: new RunningWaker(), notifications: queue);

        using var process = StartSleep();
        var key = $"bash#{process.Id}";
        map.Register(Lifecycle(key, process.Id));
        var info = new ToolTimeoutInfo(
            "bash", process.Id, AgentId.From("agent-acc"),
            TimeSpan.FromSeconds(31), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5)) {
            SessionId = SessionId.From("s-acc"),
            InstanceId = key,
        };

        await notifier.NotifyWarningAsync(info);

        var pending = queue.DequeueAll(AgentId.From("agent-acc"));
        var running = await new BackgroundStatusDigestProvider(toolMap: map).GetRunningHandlesAsync();
        var delivered = NotificationCompaction.DropStaleAssertions(pending, running);

        delivered.Should().ContainSingle("进程仍在跑，断言为真，必须让模型看到它");
        delivered[0].Kind.Should().Be(NoticeKind.Warning);
    }

    private static Process StartSleep() {
        var process = Process.Start(new ProcessStartInfo {
            FileName = "pwsh",
            Arguments = "-NoProfile -Command \"Start-Sleep -Seconds 2\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        });
        process.Should().NotBeNull();
        return process;
    }

    private static ToolLifecycleInfo Lifecycle(string instanceId, int pid) => new(
        ToolName: ToolName.Parse("bash"),
        ProcessId: pid,
        StartTime: DateTime.UtcNow,
        TimeoutDuration: TimeSpan.FromMinutes(10),
        WarningThreshold: TimeSpan.FromSeconds(30),
        KillThreshold: TimeSpan.FromMinutes(5),
        AgentId: AgentId.From("agent-acc")) {
        InstanceId = instanceId,
        SessionId = SessionId.From("s-acc"),
    };

    /// <summary>会话在跑的唤醒结果 — 通知走队列而不是新轮。</summary>
    private sealed class RunningWaker : IAgentWaker {
        public Task<WakeOutcome> WakeAsync(
            SessionId sessionId, WakeReason reason, string text, CancellationToken ct = default) =>
            Task.FromResult(WakeOutcome.RunningNoop);

        public AgentWakeStats GetStats() => new(0, 0, 0, 0, 0);
    }
}
