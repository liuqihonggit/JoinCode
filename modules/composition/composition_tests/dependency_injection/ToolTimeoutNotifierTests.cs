namespace Core.Tests.DependencyInjection;

/// <summary>
/// ToolTimeoutNotifier 唤醒寻址测试（ADR 0171）— 会话身份必须来自生命周期条目，而不是监控循环外的 AsyncLocal。
/// </summary>
public sealed class ToolTimeoutNotifierTests {
    [Fact]
    public async Task NotifyWarning_Should_Enqueue_To_SessionId_Carried_By_Info() {
        var mailbox = new SteerInputMailbox();
        var notifier = new ToolTimeoutNotifier(mailbox);
        var info = new ToolTimeoutInfo(
            "bash:dotnet build",
            4242,
            null,
            TimeSpan.FromSeconds(35),
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMinutes(5)) {
            SessionId = SessionId.From("s-42"),
            InstanceId = "bash:dotnet build#4242",
        };

        await notifier.NotifyWarningAsync(info);

        mailbox.HasPending(SessionId.From("s-42")).Should().BeTrue();
        var drained = mailbox.DrainAll(SessionId.From("s-42"));
        drained.Should().ContainSingle();
        drained[0].Should().Contain("bash:dotnet build").And.Contain("35");
    }

    [Fact]
    public async Task NotifyWarning_Should_Stay_Silent_When_No_Session_Attribution() {
        var mailbox = new SteerInputMailbox();
        var notifier = new ToolTimeoutNotifier(mailbox);
        var info = new ToolTimeoutInfo(
            "bash:ls",
            1,
            null,
            TimeSpan.FromSeconds(35),
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMinutes(5));

        await notifier.NotifyWarningAsync(info);

        mailbox.HasPending(SessionId.From("s-42")).Should().BeFalse();
    }

    /// <summary>最简唤醒目标 — 固定"是否在跑"与"是否受理开轮"</summary>
    private sealed class StaticWakeTarget(bool running, bool accept = true) : IAgentWakeTarget {
        private readonly bool _running = running;
        private readonly bool _accept = accept;

        /// <summary>收到的开轮文本</summary>
        public List<string> Started { get; } = [];

        /// <inheritdoc />
        public bool IsTurnRunning(SessionId sessionId) => _running;

        /// <inheritdoc />
        public bool TryStartTurn(SessionId sessionId, string text) {
            Started.Add(text);
            return _accept;
        }
    }

    [Fact]
    public async Task NotifyWarning_Should_Open_Turn_When_Session_Idle() {
        var mailbox = new SteerInputMailbox();
        var waker = new AgentWaker();
        var target = new StaticWakeTarget(running: false);
        waker.Register(SessionId.From("s-42"), target);
        var notifier = new ToolTimeoutNotifier(mailbox, waker: waker);
        var info = TimeoutInfo("bash:dotnet build", 4242) with { SessionId = SessionId.From("s-42") };

        await notifier.NotifyWarningAsync(info);

        target.Started.Should().ContainSingle("空闲会话应直接开出 wakeup turn");
        mailbox.HasPending(SessionId.From("s-42")).Should().BeFalse("同一提示不得既进邮箱又进新轮");
    }

    [Fact]
    public async Task NotifyWarning_Should_Use_Mailbox_When_Turn_Running() {
        var mailbox = new SteerInputMailbox();
        var waker = new AgentWaker();
        var target = new StaticWakeTarget(running: true);
        waker.Register(SessionId.From("s-42"), target);
        var notifier = new ToolTimeoutNotifier(mailbox, waker: waker);
        var info = TimeoutInfo("bash:dotnet build", 4242) with { SessionId = SessionId.From("s-42") };

        await notifier.NotifyWarningAsync(info);

        target.Started.Should().BeEmpty("轮次在跑时由步首排空消费，不重复开轮");
        mailbox.HasPending(SessionId.From("s-42")).Should().BeTrue("运行中必须落到 steer 邮箱");
    }

    [Fact]
    public async Task NotifyKill_Should_Open_Turn_When_Session_Idle() {
        var mailbox = new SteerInputMailbox();
        var waker = new AgentWaker();
        var target = new StaticWakeTarget(running: false);
        waker.Register(SessionId.From("s-42"), target);
        var notifier = new ToolTimeoutNotifier(mailbox, waker: waker);
        var info = TimeoutInfo("bash:dotnet build", 4242) with { SessionId = SessionId.From("s-42") };

        await notifier.NotifyKillAsync(info);

        target.Started.Should().ContainSingle();
        // ADR 0172: 到期不再处决，提示语必须如实说"仍在运行"，否则主代理会以为任务已死而去重跑
        target.Started[0].Should().Contain("tool-expired").And.Contain("仍在运行");
        mailbox.HasPending(SessionId.From("s-42")).Should().BeFalse();
    }

    [Fact]
    public async Task NotifyKill_Should_Carry_Cancel_Handle_When_Task_Is_Backgrounded() {
        var mailbox = new SteerInputMailbox();
        var waker = new AgentWaker();
        var target = new StaticWakeTarget(running: false);
        waker.Register(SessionId.From("s-42"), target);
        var notifier = new ToolTimeoutNotifier(mailbox, waker: waker);
        var info = TimeoutInfo("bash:dotnet build", 4242) with { SessionId = SessionId.From("s-42"), BackgroundTaskId = TaskId.From("local_bash_abc") };

        await notifier.NotifyKillAsync(info);

        // ADR 0172 终止面：到期提示必须带上可直接兑换的句柄，否则"决定权"是空的
        target.Started.Should().ContainSingle();
        target.Started[0].Should().Contain("shell_background_cancel").And.Contain("local_bash_abc");
    }

    [Fact]
    public async Task NotifyKill_Should_Carry_Historical_Duration_And_Suggested_Timeout() {
        var waker = new AgentWaker();
        var target = new StaticWakeTarget(running: false);
        waker.Register(SessionId.From("s-42"), target);
        var history = new FixedDurationHistory(TimeSpan.FromMinutes(4));
        var notifier = new ToolTimeoutNotifier(new SteerInputMailbox(), waker: waker, durations: history);
        var info = TimeoutInfo("bash:dotnet build", 4242) with { SessionId = SessionId.From("s-42"), CommandSignature = "w3::dotnet build" };

        await notifier.NotifyKillAsync(info);

        // ADR 0172 时长记忆：提示要直接给数字，不能只让模型"记得上次跑了 4 分钟"
        target.Started.Should().ContainSingle();
        target.Started[0].Should().Contain("4m0s").And.Contain("timeout_ms");
    }

    [Fact]
    public async Task NotifyWarning_Should_Not_Promise_Auto_Kill() {
        var mailbox = new SteerInputMailbox();
        var notifier = new ToolTimeoutNotifier(mailbox);
        var info = TimeoutInfo("bash:dotnet build", 4242) with { SessionId = SessionId.From("s-42") };

        await notifier.NotifyWarningAsync(info);

        // ADR 0172: 执行层不再到点处决，告警文案不能还承诺"回复结束就杀进程"
        var prompt = mailbox.DrainAll(SessionId.From("s-42")).Single();
        prompt.Should().Contain("不会自动终止");
        prompt.Should().NotContain("回复\"结束\" — 终止工具进程");
    }

    [Fact]
    public async Task NotifyHardLimit_Should_Offer_Extend_And_Cancel() {
        var waker = new AgentWaker();
        var target = new StaticWakeTarget(running: false);
        waker.Register(SessionId.From("s-42"), target);
        var notifier = new ToolTimeoutNotifier(new SteerInputMailbox(), waker: waker);
        var info = TimeoutInfo("bash:dotnet build", 4242) with { SessionId = SessionId.From("s-42"), BackgroundTaskId = TaskId.From("local_bash_abc") };

        await notifier.NotifyHardLimitAsync(info);

        // ADR 0172: 二次确认必须给出"续期"这条活路，否则只是把处决推迟两分钟
        target.Started.Should().ContainSingle();
        target.Started[0].Should().Contain("tool-hard-limit")
            .And.Contain("shell_background_extend")
            .And.Contain("local_bash_abc");
    }

    [Fact]
    public async Task NotifyHardLimit_For_Foreground_Command_Targets_By_Pid() {
        var waker = new AgentWaker();
        var target = new StaticWakeTarget(running: false);
        waker.Register(SessionId.From("s-42"), target);
        var notifier = new ToolTimeoutNotifier(new SteerInputMailbox(), waker: waker);
        var info = TimeoutInfo("bash:dotnet build", 4242) with { SessionId = SessionId.From("s-42") };

        await notifier.NotifyHardLimitAsync(info);

        target.Started[0].Should().Contain("pid=4242", "还没转后台的命令没有 task_id，只能按 PID 续期");
    }

    /// <summary>固定历史耗时 — 只回答"典型耗时"，并记录推荐调用次数</summary>
    private sealed class FixedDurationHistory(TimeSpan typical) : JoinCode.Abstractions.Interfaces.IToolDurationHistory {
        /// <summary>建议值调用次数</summary>
        public int SuggestCalls { get; private set; }

        /// <inheritdoc />
        public int SuggestTimeoutMs(string signature, int fallbackMs) {
            SuggestCalls++;
            return (int)(typical.TotalMilliseconds * 1.25);
        }

        /// <inheritdoc />
        public void Record(string signature, int elapsedMs) { }

        /// <inheritdoc />
        public int? TypicalMs(string signature) => (int)typical.TotalMilliseconds;
    }

    /// <summary>构造一个已运行 35 秒的工具超时条目</summary>
    private static ToolTimeoutInfo TimeoutInfo(string toolName, int pid) => new(
        toolName,
        pid,
        null,
        TimeSpan.FromSeconds(35),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(5));
}
