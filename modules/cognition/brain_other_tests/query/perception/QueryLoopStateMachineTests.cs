namespace Core.Tests.Query.Perception;

/// <summary>
/// QueryLoopStateMachine — 合法迁移、非法迁移与终态收敛（ADR 0217）。
/// </summary>
public sealed class QueryLoopStateMachineTests {
    [Fact]
    public void HappyPath_TransitsThroughAllPhases() {
        var machine = new QueryLoopStateMachine();

        machine.Transit(QueryLoopOperation.BeginQuery).Should().Be(QueryLoopPhase.Perceiving);
        machine.Transit(QueryLoopOperation.PerceptionCompleted).Should().Be(QueryLoopPhase.Reasoning);
        machine.Transit(QueryLoopOperation.ResponseWithToolCalls).Should().Be(QueryLoopPhase.Acting);
        machine.Transit(QueryLoopOperation.ToolsCompleted).Should().Be(QueryLoopPhase.Observing);
        machine.Transit(QueryLoopOperation.ObservationCompleted).Should().Be(QueryLoopPhase.Perceiving);
        machine.Transit(QueryLoopOperation.PerceptionCompleted).Should().Be(QueryLoopPhase.Reasoning);
        machine.Transit(QueryLoopOperation.ResponseWithoutToolCalls).Should().Be(QueryLoopPhase.Finalizing);
        machine.Transit(QueryLoopOperation.Complete).Should().Be(QueryLoopPhase.Completed);

        machine.IsTerminal.Should().BeTrue();
    }

    [Fact]
    public void FinalizingBlocked_ReturnsToPerceiving_WithoutLosingState() {
        var machine = new QueryLoopStateMachine();
        machine.Transit(QueryLoopOperation.BeginQuery);
        machine.Transit(QueryLoopOperation.PerceptionCompleted);
        machine.Transit(QueryLoopOperation.ResponseWithoutToolCalls);

        machine.Transit(QueryLoopOperation.StopBlocked).Should().Be(QueryLoopPhase.Perceiving);
        machine.Current.Should().Be(QueryLoopPhase.Perceiving);
    }

    [Fact]
    public void TextCorrection_NextIterationReturnsToPerceiving() {
        var machine = new QueryLoopStateMachine();
        machine.Transit(QueryLoopOperation.BeginQuery);
        machine.Transit(QueryLoopOperation.PerceptionCompleted);

        machine.Transit(QueryLoopOperation.NextIteration).Should().Be(QueryLoopPhase.Perceiving);
        machine.Transit(QueryLoopOperation.PerceptionCompleted).Should().Be(QueryLoopPhase.Reasoning);
    }

    [Fact]
    public void IllegalTransition_Throws() {
        var machine = new QueryLoopStateMachine();

        var act = () => machine.Transit(QueryLoopOperation.Complete);

        act.Should().Throw<InvalidOperationException>().WithMessage("*非法 ReAct 循环迁移*");
    }

    [Fact]
    public void TerminalState_RejectsFurtherTransitions() {
        var machine = new QueryLoopStateMachine();
        machine.Transit(QueryLoopOperation.BeginQuery);
        machine.Transit(QueryLoopOperation.Cancel);

        var act = () => machine.Transit(QueryLoopOperation.BeginQuery);

        act.Should().Throw<InvalidOperationException>();
    }
}