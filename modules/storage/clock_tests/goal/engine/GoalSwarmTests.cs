namespace Core.Goal.Tests;

/// <summary>
/// GoalSwarm 蜂群 DAG 测试 — Planner 规划、依赖拓扑执行、上游结果注入、节点反馈续轮、预算收口与规划校验。
/// </summary>
public sealed class GoalSwarmTests {
    private static readonly TimeSpan DisposeTimeout = TimeSpan.FromSeconds(10);

    private static Mock<IGoalHeartbeat> CreateHeartbeatMock() {
        var heartbeat = new Mock<IGoalHeartbeat>();
        heartbeat.SetupGet(h => h.RefCount).Returns(0);
        heartbeat.SetupGet(h => h.IsActive).Returns(false);
        heartbeat.Setup(h => h.RegisterCallback(It.IsAny<Func<CancellationToken, ValueTask>>()));
        heartbeat.Setup(h => h.DisposeAsync()).Returns(new ValueTask());
        return heartbeat;
    }

    private static async ValueTask SafeDisposeAsync(GoalEngine engine) {
        try {
            await engine.DisposeAsync().AsTask().WaitAsync(DisposeTimeout).ConfigureAwait(true);
        } catch (TimeoutException) {
            System.Diagnostics.Trace.WriteLine("[GoalSwarmTests] GoalEngine 后台循环未在超时内退出");
        } catch (OperationCanceledException) {
        }
    }

    private static GoalSwarmPlannedNode Node(string id, string? objective = null, string verification = "验证通过", params string[] dependsOn) => new() {
        NodeId = id,
        Title = $"标题-{id}",
        Objective = objective ?? $"子目标-{id}",
        Verification = verification,
        Constraints = [],
        DependsOn = [.. dependsOn],
    };

    private static async IAsyncEnumerable<AgentStreamChunk> StreamRound(
        string text,
        int tokens,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) {
        await Task.CompletedTask;
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Content,
            Content = text,
            AgentId = "swarm-test-agent",
        };
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Complete,
            Content = text,
            AgentId = "swarm-test-agent",
            Usage = new TokenUsage { PromptTokens = tokens },
            ExecutionTimeMs = 10,
        };
        if (ct.IsCancellationRequested)
            yield break;
    }

    private static async IAsyncEnumerable<AgentStreamChunk> StreamEcho(
        AgentSpawnOptions opts,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) {
        await Task.CompletedTask;
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Content,
            Content = $"输出:{opts.Description}",
            AgentId = "swarm-test-agent",
        };
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Complete,
            Content = $"输出:{opts.Description}",
            AgentId = "swarm-test-agent",
            Usage = new TokenUsage { PromptTokens = 10 },
            ExecutionTimeMs = 10,
        };
        if (ct.IsCancellationRequested)
            yield break;
    }

    private static (GoalEngine Engine, List<AgentSpawnOptions> CapturedOptions, List<(string Objective, string Output)> Evaluations) CreateHarness(
        GoalSwarmPlan plan,
        Func<int, AgentSpawnOptions, CancellationToken, IAsyncEnumerable<AgentStreamChunk>> streamFactory,
        Func<int, string, string, GoalEvaluationResult> evaluate) {
        var capturedOptions = new List<AgentSpawnOptions>();
        var evaluations = new List<(string Objective, string Output)>();
        var agentService = new Mock<IAgentService>();
        var streamCall = 0;
        agentService
            .Setup(s => s.RunAgentStreamAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
            .Returns((AgentSpawnOptions opts, CancellationToken ct) => {
                capturedOptions.Add(opts);
                return streamFactory(Interlocked.Increment(ref streamCall), opts, ct);
            });

        var evaluator = new Mock<IGoalEvaluator>();
        var evalCall = 0;
        evaluator
            .Setup(e => e.EvaluateAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string objective, IReadOnlyList<string> constraints, string output, CancellationToken ct) => {
                _ = constraints;
                _ = ct;
                evaluations.Add((objective, output));
                var call = Interlocked.Increment(ref evalCall);
                return evaluate(call, objective, output);
            });

        var planner = new Mock<IGoalSwarmPlanner>();
        planner
            .Setup(p => p.PlanAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);

        var serviceProvider = new Mock<IServiceProvider>();
        serviceProvider
            .Setup(sp => sp.GetService(It.Is<Type>(t => t == typeof(IAgentService))))
            .Returns(agentService.Object);

        var engine = new GoalEngine(
            new Mock<IChatClient>().Object,
            evaluator.Object,
            heartbeat: CreateHeartbeatMock().Object,
            serviceProvider: serviceProvider.Object,
            swarmPlanner: planner.Object);
        return (engine, capturedOptions, evaluations);
    }

    [Fact]
    public async Task SwarmLoop_ExecutesDagInDependencyOrder_InjectsUpstreamAndCompletesOverall() {
        var plan = new GoalSwarmPlan {
            Nodes = [Node("research"), Node("implement", dependsOn: "research"), Node("verify", dependsOn: "implement")],
        };
        var (engine, capturedOptions, evaluations) = CreateHarness(
            plan,
            (_, opts, ct) => StreamEcho(opts, ct),
            (_, objective, _) => objective.Contains("ROOT-OBJECTIVE", StringComparison.Ordinal)
                ? GoalEvaluationResult.Completed("整体通过")
                : GoalEvaluationResult.Completed("节点通过"));

        try {
            var started = await engine.StartSwarmAsync("ROOT-OBJECTIVE", verification: "整体验证").ConfigureAwait(true);
            Assert.Equal(GoalMode.Swarm, started.Mode);

            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            var state = engine.CurrentState;
            Assert.NotNull(state);
            Assert.Equal(GoalStatus.Achieved, state!.Status);
            Assert.Equal(GoalMode.Swarm, state.Mode);
            Assert.Equal(3, state.SwarmNodes.Count);
            Assert.All(state.SwarmNodes, n => Assert.Equal(GoalNodeStatus.Completed, n.Status));
            Assert.Equal(3, state.TurnsCompleted);
            Assert.Equal(30, state.TokensUsed);
            Assert.Equal("整体通过", state.LastEvaluation?.Reason);
            Assert.Equal(4, evaluations.Count);

            capturedOptions.Should().HaveCount(3);
            capturedOptions[0].Description.Should().Be("swarm-research-round");
            capturedOptions[1].Description.Should().Be("swarm-implement-round");
            capturedOptions[2].Description.Should().Be("swarm-verify-round");
            capturedOptions[0].Prompt.Should().Contain("<swarm-node-context>")
                .And.Contain("ROOT-OBJECTIVE")
                .And.Contain("子目标-research")
                .And.Contain("无（无上游依赖）");
            capturedOptions[1].Prompt.Should().Contain("### research — 标题-research")
                .And.Contain("输出:swarm-research-round");
            capturedOptions[2].Prompt.Should().Contain("### implement — 标题-implement")
                .And.Contain("输出:swarm-implement-round");
            capturedOptions[0].GoalId.Should().Be(started.GoalId);
            capturedOptions[0].Role.Should().Be(AgentRole.Executor);
            capturedOptions[0].Variant.Should().Be(ExecutorVariant.Code);
            capturedOptions[0].FreshContext.Should().BeTrue();
            capturedOptions[0].PermissionMode.Should().Be("unattended");
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SwarmLoop_NodeFeedbackContinuesUntilNodeCompleted() {
        var plan = new GoalSwarmPlan { Nodes = [Node("work")] };
        var (engine, capturedOptions, evaluations) = CreateHarness(
            plan,
            (call, _, ct) => StreamRound($"节点第{call}轮产出", 10, ct),
            (call, objective, _) => {
                _ = objective;
                return call switch {
                    1 => GoalEvaluationResult.NotCompleted("缺少测试证据"),
                    2 => GoalEvaluationResult.Completed("节点验证通过"),
                    _ => GoalEvaluationResult.Completed("整体验证通过"),
                };
            });

        try {
            await engine.StartSwarmAsync("完成工作", verification: "运行测试通过").ConfigureAwait(true);
            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            var state = engine.CurrentState;
            Assert.NotNull(state);
            Assert.Equal(GoalStatus.Achieved, state!.Status);
            Assert.Equal(2, state.SwarmNodes[0].TurnsCompleted);
            Assert.Equal(20, state.SwarmNodes[0].TokensUsed);
            Assert.Equal("整体验证通过", state.LastEvaluation?.Reason);
            Assert.Equal(3, evaluations.Count);

            capturedOptions.Should().HaveCount(2);
            capturedOptions[0].Prompt.Should().Contain("第 1 轮");
            capturedOptions[1].Prompt.Should().Contain("第 2 轮")
                .And.Contain("缺少测试证据");
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SwarmLoop_BudgetExhausted_StopsAsBudgetLimited() {
        var plan = new GoalSwarmPlan { Nodes = [Node("work")] };
        var (engine, capturedOptions, evaluations) = CreateHarness(
            plan,
            (_, _, ct) => StreamRound("推进中", 30, ct),
            (_, _, _) => GoalEvaluationResult.NotCompleted("仍需继续"));

        try {
            await engine.StartSwarmAsync("预算测试", tokenBudget: 25).ConfigureAwait(true);
            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            var state = engine.CurrentState;
            Assert.NotNull(state);
            Assert.Equal(GoalStatus.BudgetLimited, state!.Status);
            Assert.Equal(30, state.TokensUsed);
            Assert.Contains("Token 预算耗尽: 30/25", state.LastEvaluation?.Reason);
            capturedOptions.Should().HaveCount(1);
            evaluations.Should().HaveCount(1);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public void Planner_ValidateRejectsCycleAndMissingDependency() {
        var cycle = new GoalSwarmPlanJson {
            Nodes = [
                new GoalSwarmNodeJson { Id = "a", Objective = "A", DependsOn = ["b"] },
                new GoalSwarmNodeJson { Id = "b", Objective = "B", DependsOn = ["a"] },
            ],
        };
        var cycleEx = Assert.Throws<InvalidOperationException>(() => GoalSwarmPlanner.NormalizeAndValidate(cycle));
        Assert.Contains("循环依赖", cycleEx.Message);

        var missing = new GoalSwarmPlanJson {
            Nodes = [new GoalSwarmNodeJson { Id = "a", Objective = "A", DependsOn = ["missing"] }],
        };
        var missingEx = Assert.Throws<InvalidOperationException>(() => GoalSwarmPlanner.NormalizeAndValidate(missing));
        Assert.Contains("不存在", missingEx.Message);
    }
}