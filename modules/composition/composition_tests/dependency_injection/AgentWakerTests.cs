namespace Core.Tests.DependencyInjection;

/// <summary>
/// AgentWaker 投递语义测试（ADR 0171）— 只在空闲时开轮；运行中不重复投递；同类事件有冷却。
/// </summary>
public sealed class AgentWakerTests {
    /// <summary>可编程唤醒目标 — 记录宿主侧被调用的形态</summary>
    private sealed class FakeWakeTarget : IAgentWakeTarget {
        /// <summary>是否报告有在途轮次</summary>
        public bool Running { get; set; }

        /// <summary>是否受理开轮</summary>
        public bool AcceptStart { get; set; } = true;

        /// <summary>是否抛出（验证异常不外溢）</summary>
        public bool ThrowOnStart { get; set; }

        /// <summary>收到的开轮文本</summary>
        public List<string> Started { get; } = [];

        /// <inheritdoc />
        public bool IsTurnRunning(SessionId sessionId) => Running;

        /// <inheritdoc />
        public bool TryStartTurn(SessionId sessionId, string text) {
            if (ThrowOnStart)
                throw new InvalidOperationException("宿主开轮失败");
            Started.Add(text);
            return AcceptStart;
        }
    }

    [Fact]
    public async Task Wake_Should_Return_NoTarget_When_Session_Not_Registered() {
        var waker = new AgentWaker();

        var outcome = await waker.WakeAsync(SessionId.From("s-1"), WakeReason.AgentCompleted, "<notification/>");

        outcome.Should().Be(WakeOutcome.NoTarget);
        waker.GetStats().NoTarget.Should().Be(1);
    }

    [Fact]
    public async Task Wake_Should_Not_Start_Turn_When_Running() {
        var target = new FakeWakeTarget { Running = true };
        var waker = new AgentWaker();
        waker.Register(SessionId.From("s-1"), target);

        var outcome = await waker.WakeAsync(SessionId.From("s-1"), WakeReason.AgentCompleted, "<notification/>");

        outcome.Should().Be(WakeOutcome.RunningNoop);
        target.Started.Should().BeEmpty("轮次在跑时不得重复投递，交由步首排空消费");
        waker.GetStats().RunningNoop.Should().Be(1);
    }

    [Fact]
    public async Task Wake_Should_Start_Turn_When_Idle() {
        var target = new FakeWakeTarget();
        var waker = new AgentWaker();
        waker.Register(SessionId.From("s-1"), target);

        var outcome = await waker.WakeAsync(SessionId.From("s-1"), WakeReason.AgentCompleted, "<notification/>");

        outcome.Should().Be(WakeOutcome.StartedTurn);
        target.Started.Should().ContainSingle().Which.Should().Be("<notification/>");
        waker.GetStats().StartedTurn.Should().Be(1);
    }

    [Fact]
    public async Task Wake_Should_Throttle_Same_Reason_Within_Cooldown() {
        var target = new FakeWakeTarget();
        var waker = new AgentWaker();
        waker.Register(SessionId.From("s-1"), target);

        var first = await waker.WakeAsync(SessionId.From("s-1"), WakeReason.ToolWarning, "第一次");
        var second = await waker.WakeAsync(SessionId.From("s-1"), WakeReason.ToolWarning, "第二次");

        first.Should().Be(WakeOutcome.StartedTurn);
        second.Should().Be(WakeOutcome.Throttled);
        target.Started.Should().ContainSingle("冷却窗口内同类事件只投递一次");
    }

    [Fact]
    public async Task Wake_Should_Not_Throttle_Different_Reason() {
        var target = new FakeWakeTarget();
        var waker = new AgentWaker();
        waker.Register(SessionId.From("s-1"), target);

        await waker.WakeAsync(SessionId.From("s-1"), WakeReason.ToolWarning, "告警");
        var other = await waker.WakeAsync(SessionId.From("s-1"), WakeReason.AgentCompleted, "完成");

        other.Should().Be(WakeOutcome.StartedTurn, "不同类别独立冷却，不得互相吞掉");
        target.Started.Should().HaveCount(2);
    }

    [Fact]
    public async Task Wake_Should_Reject_When_Target_Throws() {
        var target = new FakeWakeTarget { ThrowOnStart = true };
        var waker = new AgentWaker();
        waker.Register(SessionId.From("s-1"), target);

        var outcome = await waker.WakeAsync(SessionId.From("s-1"), WakeReason.AgentFailed, "<notification/>");

        outcome.Should().Be(WakeOutcome.Rejected);
        waker.GetStats().Rejected.Should().Be(1);
    }

    [Fact]
    public void Registry_Should_Report_Target_And_Forget_On_Unregister() {
        var waker = new AgentWaker();
        waker.Register(SessionId.From("s-1"), new FakeWakeTarget());

        waker.HasTarget(SessionId.From("s-1")).Should().BeTrue();
        waker.Unregister(SessionId.From("s-1"));
        waker.HasTarget(SessionId.From("s-1")).Should().BeFalse();
    }
}
