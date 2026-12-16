namespace Core.Goal.Tests;

/// <summary>
/// GoalStateTransitions 单元测试 — 验证目标状态转换规则正确性
/// </summary>
public sealed class GoalStateTransitionsTests {
    [Fact]
    public void IsTerminal_ShouldReturnTrue_OnlyForTerminalStates() {
        GoalStateTransitions.IsTerminal(GoalStatus.Achieved).Should().BeTrue();
        GoalStateTransitions.IsTerminal(GoalStatus.Unmet).Should().BeTrue();
        GoalStateTransitions.IsTerminal(GoalStatus.BudgetLimited).Should().BeTrue();
        GoalStateTransitions.IsTerminal(GoalStatus.Pursuing).Should().BeFalse();
        GoalStateTransitions.IsTerminal(GoalStatus.Paused).Should().BeFalse();
    }

    [Fact]
    public void CanTransitionTo_ShouldAllowPursuingToPausedAchievedUnmetBudgetLimited() {
        GoalStateTransitions.CanTransitionTo(GoalStatus.Pursuing, GoalStatus.Paused).Should().BeTrue();
        GoalStateTransitions.CanTransitionTo(GoalStatus.Pursuing, GoalStatus.Achieved).Should().BeTrue();
        GoalStateTransitions.CanTransitionTo(GoalStatus.Pursuing, GoalStatus.Unmet).Should().BeTrue();
        GoalStateTransitions.CanTransitionTo(GoalStatus.Pursuing, GoalStatus.BudgetLimited).Should().BeTrue();
    }

    [Fact]
    public void CanTransitionTo_ShouldAllowPausedToPursuingAndUnmet() {
        GoalStateTransitions.CanTransitionTo(GoalStatus.Paused, GoalStatus.Pursuing).Should().BeTrue();
        GoalStateTransitions.CanTransitionTo(GoalStatus.Paused, GoalStatus.Unmet).Should().BeTrue();
    }

    [Fact]
    public void CanTransitionTo_ShouldDenyPausedToAchievedOrBudgetLimited() {
        GoalStateTransitions.CanTransitionTo(GoalStatus.Paused, GoalStatus.Achieved).Should().BeFalse();
        GoalStateTransitions.CanTransitionTo(GoalStatus.Paused, GoalStatus.BudgetLimited).Should().BeFalse();
    }

    [Fact]
    public void CanTransitionTo_ShouldAllowTerminalToPursuingAndUnmet() {
        foreach (var terminal in new[] { GoalStatus.Achieved, GoalStatus.Unmet, GoalStatus.BudgetLimited }) {
            GoalStateTransitions.CanTransitionTo(terminal, GoalStatus.Pursuing).Should().BeTrue(
                $"{terminal} 应能转 Pursuing(Start重新开始)");
            GoalStateTransitions.CanTransitionTo(terminal, GoalStatus.Unmet).Should().BeTrue(
                $"{terminal} 应能转 Unmet(Clear放弃)");
        }
    }

    [Fact]
    public void CanTransitionTo_ShouldDenyTerminalToPausedOrAchievedOrBudgetLimited() {
        foreach (var terminal in new[] { GoalStatus.Achieved, GoalStatus.Unmet, GoalStatus.BudgetLimited }) {
            if (terminal == GoalStatus.Achieved) {
                GoalStateTransitions.CanTransitionTo(terminal, GoalStatus.Paused).Should().BeFalse();
                GoalStateTransitions.CanTransitionTo(terminal, GoalStatus.BudgetLimited).Should().BeFalse();
            }

            if (terminal == GoalStatus.BudgetLimited) {
                GoalStateTransitions.CanTransitionTo(terminal, GoalStatus.Paused).Should().BeFalse();
                GoalStateTransitions.CanTransitionTo(terminal, GoalStatus.Achieved).Should().BeFalse();
            }

            if (terminal == GoalStatus.Unmet) {
                GoalStateTransitions.CanTransitionTo(terminal, GoalStatus.Paused).Should().BeFalse();
                GoalStateTransitions.CanTransitionTo(terminal, GoalStatus.Achieved).Should().BeFalse();
                GoalStateTransitions.CanTransitionTo(terminal, GoalStatus.BudgetLimited).Should().BeFalse();
            }
        }
    }

    [Fact]
    public void CanTransitionTo_ShouldAllowSelfLoop() {
        foreach (var state in Enum.GetValues<GoalStatus>()) {
            GoalStateTransitions.CanTransitionTo(state, state).Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(GoalStatus.Pursuing, GoalOperation.Pause, GoalStatus.Paused)]
    [InlineData(GoalStatus.Paused, GoalOperation.Resume, GoalStatus.Pursuing)]
    [InlineData(GoalStatus.Pursuing, GoalOperation.MarkCompleted, GoalStatus.Achieved)]
    [InlineData(GoalStatus.Unmet, GoalOperation.Start, GoalStatus.Pursuing)]
    [InlineData(GoalStatus.Achieved, GoalOperation.Reset, GoalStatus.Pursuing)]
    public void Transit_ShouldUpdateStatus_WhenTransitionAllowed(GoalStatus from, GoalOperation operation, GoalStatus expected) {
        var state = new GoalState { GoalId = "g1", Objective = "test", Status = from };

        GoalStateTransitions.Transit(state, operation);

        state.Status.Should().Be(expected);
    }

    [Theory]
    [InlineData(GoalStatus.Paused, GoalOperation.MarkCompleted)]
    [InlineData(GoalStatus.Achieved, GoalOperation.Pause)]
    [InlineData(GoalStatus.Unmet, GoalOperation.MarkCompleted)]
    [InlineData(GoalStatus.Unmet, GoalOperation.Pause)]
    public void Transit_ShouldThrowAndKeepStatus_WhenTransitionIllegal(GoalStatus from, GoalOperation operation) {
        var state = new GoalState { GoalId = "g1", Objective = "test", Status = from };
        var expectedTarget = GoalStateTransitions.TargetStatus(operation);

        var act = () => GoalStateTransitions.Transit(state, operation);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{from} → {expectedTarget}*{operation}*");
        state.Status.Should().Be(from);
    }

    [Theory]
    [InlineData(GoalStatus.Pursuing)]
    [InlineData(GoalStatus.Paused)]
    [InlineData(GoalStatus.Achieved)]
    [InlineData(GoalStatus.Unmet)]
    [InlineData(GoalStatus.BudgetLimited)]
    public void ResetProgress_ShouldReturnToPursuingAndClearProgress_ForEveryStatus(GoalStatus from) {
        var state = new GoalState {
            GoalId = "g1",
            Objective = "实现登录",
            Status = from,
            Constraints = ["不许改公共 API"],
            TokenBudget = 5000,
            TurnsCompleted = 7,
            TokensUsed = 1234,
            PausedAt = DateTime.UtcNow,
            AchievedAt = DateTime.UtcNow,
            StagnationAlertedAt = DateTime.UtcNow,
            LastEvaluation = GoalEvaluationResult.NotCompleted("还没做完"),
        };

        GoalStateTransitions.ResetProgress(state);

        state.Status.Should().Be(GoalStatus.Pursuing);
        state.TurnsCompleted.Should().Be(0);
        state.TokensUsed.Should().Be(0);
        state.PausedAt.Should().BeNull();
        state.AchievedAt.Should().BeNull();
        state.StagnationAlertedAt.Should().BeNull();
        state.LastEvaluation.Should().BeNull();
        state.GoalId.Should().Be("g1", "重置是同一目标回第一步，不是新建目标");
        state.Objective.Should().Be("实现登录");
        state.Constraints.Should().Equal("不许改公共 API");
        state.TokenBudget.Should().Be(5000, "同一目标保留预算");
    }
}