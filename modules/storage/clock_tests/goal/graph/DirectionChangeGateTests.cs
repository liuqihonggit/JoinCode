namespace Core.Tests.Goal.Graph;

/// <summary>
/// L2 换向门 — 动态改 DAG 必须先产出根因 artifact，且按任务累计封顶（DSG055 §2.4/§8.7）。
/// </summary>
public sealed class DirectionChangeGateTests {
    private static readonly DToTPolicy Policy = new(1, 3, RequireRootCause: true);

    private static GraphExecutionContext CreateContext() => new() {
        Graph = new GoalGraph {
            Name = "dtot-gate-test",
            Dag = new Dag<GoalNodePayload>(),
            StartNodeId = "node-a",
            EndNodeIds = FrozenSet.Create("end"),
        },
        State = new GoalState { GoalId = "g1", Objective = "test" },
        ChatHistory = new MessageList(),
        StateGate = new AsyncGate(),
        Clock = Mock.Of<IClockService>(),
    };

    private static GoalGraphMutator CreateMutator(GraphExecutionContext context, DToTPolicy? policy = null) =>
        new(context, null, policy ?? Policy, "node-a");

    private static GoalNodePayload Payload() => new() { Kind = GoalNodeKind.Function, Name = "fn" };

    [Fact]
    public async Task AddNode_WithoutArtifact_IsRejected() {
        await using var context = CreateContext();
        var mutator = CreateMutator(context);

        var act = () => mutator.AddNode("n1", Payload());

        act.Should().Throw<InvalidOperationException>().WithMessage("*DTOT-DIRECTION-CHANGE*BeginDirectionChange*");
        context.DirectionChanges.Should().BeEmpty();
    }

    [Fact]
    public async Task AddEdge_WithoutArtifact_IsRejected() {
        await using var context = CreateContext();
        var mutator = CreateMutator(context);

        var act = () => mutator.AddEdge("e1", "a", "b");

        act.Should().Throw<InvalidOperationException>().WithMessage("*DTOT-DIRECTION-CHANGE*");
    }

    [Fact]
    public async Task BeginWithEmptyRootCause_IsRejected() {
        await using var context = CreateContext();
        var mutator = CreateMutator(context);

        var act = () => mutator.BeginDirectionChange("卡在 X", "   ", "换 Y");

        act.Should().Throw<InvalidOperationException>().WithMessage("*缺少根因*");
        mutator.DirectionChanges.Should().BeEmpty();
    }

    [Fact]
    public async Task BeginThenMutate_RecordsSingleArtifactForWholeNode() {
        await using var context = CreateContext();
        var mutator = CreateMutator(context);

        mutator.BeginDirectionChange("卡在 X", "根因是 Y", "新方向绕开 Y");
        mutator.AddNode("n1", Payload());
        mutator.AddEdge("e1", "n1", "n2");
        mutator.AddEndNode("n2");

        mutator.DirectionChanges.Should().ContainSingle();
        mutator.DirectionChanges[0].RootCause.Should().Be("根因是 Y");
        mutator.DirectionChanges[0].ChangeIndex.Should().Be(1);
        mutator.DirectionChanges[0].NodeId.Should().Be("node-a");
    }

    [Fact]
    public async Task ExceedingLimit_TerminatesAndThrows() {
        await using var context = CreateContext();
        var policy = new DToTPolicy(1, 2, RequireRootCause: true);

        for (var index = 1; index <= 2; index++) {
            var mutator = CreateMutator(context, policy);
            mutator.BeginDirectionChange($"受阻{index}", $"根因{index}", "新方向");
            mutator.AddNode($"n{index}", Payload());
        }

        var rejected = CreateMutator(context, policy);
        var act = () => rejected.BeginDirectionChange("受阻3", "根因3", "新方向");

        act.Should().Throw<InvalidOperationException>().WithMessage("*换向次数超限*");
        context.CoordinatorTerminated.Should().BeTrue("超限即终止循环，转用户确认");
        context.DirectionChangeLimitExceeded.Should().BeTrue();
        context.DirectionChanges.Should().HaveCount(2, "超限的换向不得入账");
    }

    [Fact]
    public async Task PlannedExpansion_BypassesGateAndIsNotCounted() {
        await using var context = CreateContext();
        var mutator = CreateMutator(context);

        mutator.AddPlannedNode("w1", Payload());
        mutator.AddPlannedEdge("e1", "w1", "w2");

        mutator.DirectionChanges.Should().BeEmpty();
        context.CoordinatorTerminated.Should().BeFalse();
    }

    [Fact]
    public async Task RequireRootCauseFalse_AllowsEmptyRootCause() {
        await using var context = CreateContext();
        var mutator = CreateMutator(context, new DToTPolicy(1, 3, RequireRootCause: false));

        mutator.BeginDirectionChange("受阻", "", "新方向");

        mutator.DirectionChanges.Should().ContainSingle();
    }

    [Fact]
    public void EmbeddedPolicy_LoadsConfiguredThresholds() {
        var policy = DToTPolicyLoader.LoadEmbedded();

        policy.MaxDirectionChanges.Should().Be(3);
        policy.RequireRootCause.Should().BeTrue();
    }

    [Fact]
    public void PolicyParse_RejectsNonPositiveLimit() {
        var act = () => DToTPolicyLoader.Parse("version: 1\ndirection_change:\n  max_changes: 0\n", "test");

        act.Should().Throw<InvalidOperationException>().WithMessage("*max_changes*");
    }
}
