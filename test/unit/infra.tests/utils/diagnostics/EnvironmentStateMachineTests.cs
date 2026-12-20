namespace Infra.Utils.Tests;

/// <summary>推荐投递与人工通知状态机（DSG074）— 显式触发原语与状态转换。</summary>
public sealed class EnvironmentStateMachineTests {
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-21T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

    private static Infrastructure.Diagnostics.RuntimeEventDeliveryLevel Policy(
        string name, Infrastructure.Diagnostics.RuntimeDeliveryTrigger[] triggers,
        int intervalSeconds = 0, int timerSeconds = 0, bool flushOnEnd = true) =>
        new() {
            Name = name,
            Label = name,
            Triggers = triggers,
            IntervalSeconds = intervalSeconds,
            TimerSeconds = timerSeconds,
            FlushOnEnd = flushOnEnd,
        };

    private static Infrastructure.Diagnostics.EnvironmentEvent Evt(string id) =>
        new() { Id = id, Kind = "git_worktree_overlap", Key = "repo", NewValue = "feature/x", Summary = id };

    [Fact]
    public void DeliveryMachine_RoundCommitAndInterval_AreIndependentTriggers() {
        var machine = new Infrastructure.Diagnostics.EnvironmentDeliveryMachine(
            Policy("normal", [Infrastructure.Diagnostics.RuntimeDeliveryTrigger.Round, Infrastructure.Diagnostics.RuntimeDeliveryTrigger.EveryCommit, Infrastructure.Diagnostics.RuntimeDeliveryTrigger.Interval], intervalSeconds: 600),
            T0);
        machine.Enqueue(Evt("e1"), T0);
        machine.State.Should().Be(Infrastructure.Diagnostics.EnvironmentDeliveryState.Holding);
        machine.Tick(T0, roundAdvanced: false, commitArrived: false, flush: false).Should().BeEmpty();
        machine.Tick(T0.AddSeconds(599), roundAdvanced: false, commitArrived: false, flush: false).Should().BeEmpty();

        var byCommit = machine.Tick(T0.AddSeconds(10), roundAdvanced: false, commitArrived: true, flush: false);
        byCommit.Should().ContainSingle(e => e.Id == "e1");
        machine.State.Should().Be(Infrastructure.Diagnostics.EnvironmentDeliveryState.Idle);

        machine.Enqueue(Evt("e2"), T0.AddSeconds(20));
        machine.Tick(T0.AddSeconds(30), roundAdvanced: false, commitArrived: false, flush: false).Should().BeEmpty();
        machine.Tick(T0.AddSeconds(40), roundAdvanced: true, commitArrived: false, flush: false)
            .Should().ContainSingle(e => e.Id == "e2", "轮次推进独立触发");

        machine.Enqueue(Evt("e3"), T0.AddSeconds(50));
        var byInterval = machine.Tick(T0.AddSeconds(640), roundAdvanced: false, commitArrived: false, flush: false);
        byInterval.Should().ContainSingle(e => e.Id == "e3", "距上次投递满 600 秒触发");
    }

    [Fact]
    public void DeliveryMachine_EveryStepAndTimer_AndFlushDiscard() {
        var step = new Infrastructure.Diagnostics.EnvironmentDeliveryMachine(
            Policy("urgent", [Infrastructure.Diagnostics.RuntimeDeliveryTrigger.EveryStep]), T0);
        step.Enqueue(Evt("u1"), T0);
        step.Tick(T0, false, false, false).Should().ContainSingle(e => e.Id == "u1");

        var timer = new Infrastructure.Diagnostics.EnvironmentDeliveryMachine(
            Policy("timer", [Infrastructure.Diagnostics.RuntimeDeliveryTrigger.Timer], timerSeconds: 300), T0);
        timer.Enqueue(Evt("t1"), T0);
        timer.Tick(T0.AddSeconds(299), false, false, false).Should().BeEmpty();
        timer.Tick(T0.AddSeconds(300), false, false, false).Should().ContainSingle(e => e.Id == "t1");

        var discard = new Infrastructure.Diagnostics.EnvironmentDeliveryMachine(
            Policy("drop", [Infrastructure.Diagnostics.RuntimeDeliveryTrigger.Interval], intervalSeconds: 600, flushOnEnd: false), T0);
        discard.Enqueue(Evt("d1"), T0);
        discard.Tick(T0.AddSeconds(1), false, false, flush: true).Should().BeEmpty();
        discard.State.Should().Be(Infrastructure.Diagnostics.EnvironmentDeliveryState.Idle);
        discard.PendingCount.Should().Be(0, "flush_on_end=false 的队列在收尾时静默丢弃");
    }

    [Fact]
    public void NotifyGate_CooldownBlocksUntilElapsed() {
        var cooling = new Infrastructure.Diagnostics.EnvironmentNotifyGate(T0, T0.AddMinutes(-1), TimeSpan.FromMinutes(10));
        cooling.State.Should().Be(Infrastructure.Diagnostics.EnvironmentNotifyState.Cooldown);
        cooling.TrySend().Should().BeFalse("冷却期内抑制重复通知");

        var expired = new Infrastructure.Diagnostics.EnvironmentNotifyGate(T0, T0.AddMinutes(-11), TimeSpan.FromMinutes(10));
        expired.State.Should().Be(Infrastructure.Diagnostics.EnvironmentNotifyState.Ready);
        expired.TrySend().Should().BeTrue();
        expired.State.Should().Be(Infrastructure.Diagnostics.EnvironmentNotifyState.Cooldown);
        expired.TrySend().Should().BeFalse();
    }
}
