namespace Core.Tests.Query.Perception;

/// <summary>后台任务健康状态机 — 入口 Running，出口 Escalated，非法迁移落空。</summary>
public sealed class ToolTaskHealthStateMachineTests {
    [Fact]
    public void Transitions_RunningToEscalated_InOrder() {
        var machine = new ToolTaskHealthStateMachine();

        machine.Phase.Should().Be(ToolTaskHealthState.Running);
        machine.TryTransit(ToolTaskHealthOperation.MarkSuspect).Should().BeTrue();
        machine.Phase.Should().Be(ToolTaskHealthState.Suspect);
        machine.TryTransit(ToolTaskHealthOperation.Diagnose).Should().BeTrue();
        machine.Phase.Should().Be(ToolTaskHealthState.Diagnosing);
        machine.TryTransit(ToolTaskHealthOperation.Escalate).Should().BeTrue();
        machine.Phase.Should().Be(ToolTaskHealthState.Escalated);
    }

    [Fact]
    public void Transitions_IllegalOrder_ReturnsFalse() {
        var machine = new ToolTaskHealthStateMachine();

        machine.TryTransit(ToolTaskHealthOperation.Escalate).Should().BeFalse();
        machine.Phase.Should().Be(ToolTaskHealthState.Running);
    }
}