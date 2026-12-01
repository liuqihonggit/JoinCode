namespace Core.Tests.Goal.Graph;

/// <summary>
/// L2 换向门 — 动态改 DAG 必须先产出根因 artifact，且按任务累计封顶（DSG055 §2.4/§8.7）。
/// </summary>
public sealed class DirectionChangeGateTests {
    private static readonly DToTPolicy Policy = new(1, 3, RequireRootCause: true);

    private static readonly string[] Evidence = ["tests/A.Tests.cs:42 断言失败（2 次重试）"];

    private static GraphExecutionContext CreateContext(bool withFailure = true) {
        var context = new GraphExecutionContext {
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
        if (withFailure) {
            context.SetRetryCount("node-a", 1);
        }
        return context;
    }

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

        var act = () => mutator.BeginDirectionChange("卡在 X", "   ", "换 Y", Evidence);

        act.Should().Throw<InvalidOperationException>().WithMessage("*缺少根因*");
        mutator.DirectionChanges.Should().BeEmpty();
    }

    [Fact]
    public async Task BeginWithoutEvidenceRefs_IsRejected() {
        await using var context = CreateContext();
        var mutator = CreateMutator(context);

        var act = () => mutator.BeginDirectionChange("卡在 X", "根因是 Y", "新方向绕开 Y", []);

        act.Should().Throw<InvalidOperationException>().WithMessage("*缺少受阻证据引用*");
    }

    [Fact]
    public async Task BeginWithoutObstacleOrWhy_IsRejected() {
        await using var context = CreateContext();
        var mutator = CreateMutator(context);

        var noObstacle = () => mutator.BeginDirectionChange("  ", "根因", "新方向", Evidence);
        noObstacle.Should().Throw<InvalidOperationException>().WithMessage("*缺少受阻事实*");

        var noWhy = () => mutator.BeginDirectionChange("卡在 X", "根因", " ", Evidence);
        noWhy.Should().Throw<InvalidOperationException>().WithMessage("*未说明新方向*");
    }

    [Fact]
    public async Task BeginWithoutDeterministicFailureEvidence_IsRejected() {
        await using var context = CreateContext(withFailure: false);
        var mutator = CreateMutator(context);

        var act = () => mutator.BeginDirectionChange("卡在 X", "根因是 Y", "新方向绕开 Y", Evidence);

        act.Should().Throw<InvalidOperationException>().WithMessage("*缺少确定性受阻证据*");
        mutator.DirectionChanges.Should().BeEmpty();
    }

    [Fact]
    public async Task BeginWithRepeatedObstacle_IsAllowedWithoutNodeFailure() {
        await using var context = CreateContext(withFailure: false);
        var mutator = CreateMutator(context);

        // 第一次受阻必须已有失败证据；补齐后记录一次，第二次同 obstacle 即算「确定奇异点」
        context.SetRetryCount("node-a", 1);
        mutator.BeginDirectionChange("卡在 X", "根因是 Y", "新方向绕开 Y", Evidence);
        context.SetRetryCount("node-a", 0);

        var second = CreateMutator(context);
        second.BeginDirectionChange("卡在 X", "根因是 Y", "新方向绕开 Y", Evidence);

        context.DirectionChanges.Should().HaveCount(2);
    }

    [Fact]
    public async Task BeginThenMutate_RecordsSingleArtifactForWholeNode() {
        await using var context = CreateContext();
        var mutator = CreateMutator(context);

        mutator.BeginDirectionChange("卡在 X", "根因是 Y", "新方向绕开 Y", Evidence);
        mutator.AddNode("n1", Payload());
        mutator.AddEdge("e1", "n1", "n2");
        mutator.AddEndNode("n2");

        mutator.DirectionChanges.Should().ContainSingle();
        mutator.DirectionChanges[0].RootCause.Should().Be("根因是 Y");
        mutator.DirectionChanges[0].ChangeIndex.Should().Be(1);
        mutator.DirectionChanges[0].NodeId.Should().Be("node-a");
        mutator.DirectionChanges[0].EvidenceRefs.Should().ContainSingle();
    }

    [Fact]
    public async Task ExceedingLimit_TerminatesAndThrows() {
        await using var context = CreateContext();
        var policy = new DToTPolicy(1, 2, RequireRootCause: true);

        for (var index = 1; index <= 2; index++) {
            var mutator = CreateMutator(context, policy);
            mutator.BeginDirectionChange($"受阻{index}", $"根因{index}", "新方向", Evidence);
            mutator.AddNode($"n{index}", Payload());
        }

        var rejected = CreateMutator(context, policy);
        var act = () => rejected.BeginDirectionChange("受阻3", "根因3", "新方向", Evidence);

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

        mutator.BeginDirectionChange("受阻", "", "新方向", Evidence);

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
