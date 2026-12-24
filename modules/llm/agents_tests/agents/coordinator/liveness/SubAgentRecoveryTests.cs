namespace Sync.Tests.Agents.Coordinator.Liveness;

/// <summary>
/// P1-1 子代理恢复状态机与渐进压缩链配置测试：
/// 迁移表/并发互斥、激活失败回 Idle、配置严格解析。
/// </summary>
public sealed class SubAgentRecoveryTests {
    private static string ValidYaml() => string.Join("\n",
        "schema_version: 1",
        "compaction_chain:",
        "  - light",
        "  - aggressive",
        "  - exit-with-summary",
        "levels:",
        "  light:",
        "    kind: fold",
        "    decision: fold_normal",
        "  aggressive:",
        "    kind: fold",
        "    decision: fold_aggressive",
        "  exit-with-summary:",
        "    kind: summary",
        "summary_recent_messages: 10");

    [Fact]
    public void Default_LoadsThreeStageChain() {
        var data = SubAgentRecoveryData.Default;

        data.CompactionChain.Select(s => s.Id).Should().Equal("light", "aggressive", "exit-with-summary");
        data.CompactionChain[0].Kind.Should().Be(SubAgentRecoveryStepKind.Fold);
        data.CompactionChain[0].Decision.Should().Be(ContextFoldDecision.FoldNormal);
        data.CompactionChain[1].Decision.Should().Be(ContextFoldDecision.FoldAggressive);
        data.CompactionChain[2].Kind.Should().Be(SubAgentRecoveryStepKind.Summary);
        data.SummaryRecentMessages.Should().Be(10);
    }

    [Fact]
    public void Parse_InvalidConfigs_FailFast() {
        var cases = new[] {
            ValidYaml().Replace("summary_recent_messages: 10", "summary_recent_messages: 0"),
            ValidYaml().Replace("summary_recent_messages: 10", "summary_recent_messages: 10\nunknown_key: 1"),
            ValidYaml().Replace("decision: fold_normal", "decision: none"),
            ValidYaml().Replace("  - aggressive\n", "  - light\n"),
            ValidYaml().Replace("  - exit-with-summary\nlevels:", "  - exit-with-summary\n  - light\nlevels:"),
        };

        foreach (var yaml in cases) {
            Action act = () => SubAgentRecoveryData.Parse(yaml, "test");
            act.Should().Throw<InvalidOperationException>();
        }
    }

    [Fact]
    public void Parse_ChainNotEndingWithSummary_FailsFast() {
        var yaml = string.Join("\n",
            "schema_version: 1",
            "compaction_chain:",
            "  - exit-with-summary",
            "  - light",
            "levels:",
            "  light:",
            "    kind: fold",
            "    decision: fold_normal",
            "  exit-with-summary:",
            "    kind: summary",
            "summary_recent_messages: 10");

        Action act = () => SubAgentRecoveryData.Parse(yaml, "test");

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void StateMachine_DuplicateStall_Rejected() {
        var sm = new SubAgentRecoveryStateMachine();

        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.Stalled, out var firstFrom, out var firstTo).Should().BeTrue();
        sm.GetPhase(AgentId.From("agent-1")).Should().Be(SubAgentStallDefensePhase.Activating);
        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.Stalled, out _, out _).Should().BeFalse();
        firstFrom.Should().Be(SubAgentStallDefensePhase.Idle);
        firstTo.Should().Be(SubAgentStallDefensePhase.Activating);
        sm.Count.Should().Be(1);
    }

    [Fact]
    public void StateMachine_ActivationFailed_ReturnsToIdleAfterCompaction() {
        var sm = new SubAgentRecoveryStateMachine();

        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.Stalled, out _, out _).Should().BeTrue();
        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.ActivationFailed, out _, out var compacting).Should().BeTrue();
        compacting.Should().Be(SubAgentStallDefensePhase.Compacting);
        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.CompactionCompleted, out _, out var idle).Should().BeTrue();
        idle.Should().Be(SubAgentStallDefensePhase.Idle);
        sm.Count.Should().Be(0);
        sm.GetPhase(AgentId.From("agent-1")).Should().Be(SubAgentStallDefensePhase.Idle);
    }

    [Fact]
    public void StateMachine_RecoveryTimeout_GoesThroughCompacting() {
        var sm = new SubAgentRecoveryStateMachine();

        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.Stalled, out _, out _).Should().BeTrue();
        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.ActivationSucceeded, out _, out var awaiting).Should().BeTrue();
        awaiting.Should().Be(SubAgentStallDefensePhase.AwaitingRecovery);
        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.RecoveryTimeout, out _, out var compacting).Should().BeTrue();
        compacting.Should().Be(SubAgentStallDefensePhase.Compacting);
    }

    [Fact]
    public void StateMachine_MarkRecovered_ClearsAwaitingRecovery() {
        var sm = new SubAgentRecoveryStateMachine();
        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.Stalled, out _, out _).Should().BeTrue();
        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.ActivationSucceeded, out _, out _).Should().BeTrue();

        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.RecoveryObserved, out _, out var idle).Should().BeTrue();

        idle.Should().Be(SubAgentStallDefensePhase.Idle);
        sm.Count.Should().Be(0);
        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.RecoveryTimeout, out _, out _).Should().BeFalse();
    }

    [Fact]
    public void StateMachine_ChainStalled_TakesOverInFlightRecovery() {
        var sm = new SubAgentRecoveryStateMachine();
        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.Stalled, out _, out _).Should().BeTrue();
        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.ActivationSucceeded, out _, out _).Should().BeTrue();

        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.ChainStalled, out _, out var compacting).Should().BeTrue();
        compacting.Should().Be(SubAgentStallDefensePhase.Compacting);
        sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.ActivationSucceeded, out _, out _).Should().BeFalse();
    }

    [Fact]
    public void StateMachine_ConcurrentStall_OnlyOneWins() {
        var sm = new SubAgentRecoveryStateMachine();
        var winners = 0;

        Enumerable.Range(0, 16).AsParallel().ForAll(i => {
            if (sm.TryTransit(AgentId.From("agent-1"), SubAgentStallDefenseEvent.Stalled, out _, out _)) {
                Interlocked.Increment(ref winners);
            }
        });

        winners.Should().Be(1);
        sm.GetPhase(AgentId.From("agent-1")).Should().Be(SubAgentStallDefensePhase.Activating);
    }
}