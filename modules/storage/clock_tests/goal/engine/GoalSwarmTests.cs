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
        NodeId = NodeId.From(id),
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
            AgentId = AgentId.From("swarm-test-agent"),
        };
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Complete,
            Content = text,
            AgentId = AgentId.From("swarm-test-agent"),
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
            AgentId = AgentId.From("swarm-test-agent"),
        };
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Complete,
            Content = $"输出:{opts.Description}",
            AgentId = AgentId.From("swarm-test-agent"),
            Usage = new TokenUsage { PromptTokens = 10 },
            ExecutionTimeMs = 10,
        };
        if (ct.IsCancellationRequested)
            yield break;
    }

    private static (GoalEngine Engine, List<AgentSpawnOptions> CapturedOptions, List<(string Objective, string Output)> Evaluations) CreateHarness(
        GoalSwarmPlan plan,
        Func<int, AgentSpawnOptions, CancellationToken, IAsyncEnumerable<AgentStreamChunk>> streamFactory,
        Func<int, string, string, GoalEvaluationResult> evaluate) =>
        CreateHarnessAsync(plan, streamFactory, (call, objective, output) => Task.FromResult(evaluate(call, objective, output)));

    private static (GoalEngine Engine, List<AgentSpawnOptions> CapturedOptions, List<(string Objective, string Output)> Evaluations) CreateHarnessAsync(
        GoalSwarmPlan plan,
        Func<int, AgentSpawnOptions, CancellationToken, IAsyncEnumerable<AgentStreamChunk>> streamFactory,
        Func<int, string, string, Task<GoalEvaluationResult>> evaluateAsync) {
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
            .Returns((string objective, IReadOnlyList<string> constraints, string output, CancellationToken ct) => {
                _ = constraints;
                _ = ct;
                evaluations.Add((objective, output));
                var call = Interlocked.Increment(ref evalCall);
                return evaluateAsync(call, objective, output);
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

    private static async IAsyncEnumerable<AgentStreamChunk> WaitInfinite(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) {
        await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(true);
        yield break;
    }

    private static async IAsyncEnumerable<AgentStreamChunk> WaitThenRound(
        int call,
        string text,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) {
        if (call == 1) {
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(true);
            yield break;
        }
        await foreach (var chunk in StreamRound(text, 10, ct).ConfigureAwait(true))
            yield return chunk;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout) {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition()) {
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException("等待条件超时");
            await Task.Delay(10).ConfigureAwait(true);
        }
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

            var state = Assert.IsType<GoalState>(engine.CurrentState);
            Assert.Equal(GoalStatus.Achieved, state.Status);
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

            var state = Assert.IsType<GoalState>(engine.CurrentState);
            Assert.Equal(GoalStatus.Achieved, state.Status);
            Assert.Equal(2, state.SwarmNodes[0].TurnsCompleted);
            Assert.Equal(20, state.SwarmNodes[0].TokensUsed);
            Assert.Equal("整体验证通过", state.LastEvaluation?.Reason);
            Assert.Equal(3, evaluations.Count);

            capturedOptions.Should().HaveCount(2);
            capturedOptions[0].Prompt.Should().Contain("第 1 轮");
            capturedOptions[0].ConversationSnapshot.Should().BeEmpty();
            capturedOptions[1].Prompt.Should().Contain("第 2 轮")
                .And.Contain("缺少测试证据");
            capturedOptions[1].ConversationSnapshot.Should().NotBeNull();
            capturedOptions[1].ConversationSnapshot!.Should().HaveCount(2);
            capturedOptions[1].ConversationSnapshot![0].Role.Should().Be("user");
            capturedOptions[1].ConversationSnapshot![0].Content.Should().Contain("第 1 轮");
            capturedOptions[1].ConversationSnapshot![1].Role.Should().Be("assistant");
            capturedOptions[1].ConversationSnapshot![1].Content.Should().Be("节点第1轮产出");
            var node = state.SwarmNodes[0];
            node.AgentId.Should().Be(AgentId.From("swarm-test-agent"));
            node.ConversationSnapshot.Should().HaveCount(4);
            node.SnapshotUpdatedAt.Should().NotBeNull();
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

            var state = Assert.IsType<GoalState>(engine.CurrentState);
            Assert.Equal(GoalStatus.BudgetLimited, state.Status);
            Assert.Equal(30, state.TokensUsed);
            Assert.Contains("Token 预算耗尽: 30/25", state.LastEvaluation?.Reason);
            capturedOptions.Should().HaveCount(1);
            evaluations.Should().HaveCount(1);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SwarmLoop_StopPreservesSnapshot_RestartFromSnapshotContinues() {
        var plan = new GoalSwarmPlan { Nodes = [Node("work")] };
        var secondStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (engine, capturedOptions, _) = CreateHarnessAsync(
            plan,
            (call, opts, ct) => {
                _ = opts;
                if (call == 2)
                    secondStarted.TrySetResult(true);
                return call switch {
                    1 => StreamRound("第一轮思考", 10, ct),
                    2 => WaitInfinite(ct),
                    _ => StreamRound("第二轮完成", 10, ct),
                };
            },
            (call, _, _) => Task.FromResult(call switch {
                1 => GoalEvaluationResult.NotCompleted("继续"),
                2 => GoalEvaluationResult.Completed("节点通过"),
                _ => GoalEvaluationResult.Completed("整体通过"),
            }));

        try {
            await engine.StartSwarmAsync("完成工作", verification: "运行测试通过").ConfigureAwait(true);
            await secondStarted.Task.WaitAsync(DisposeTimeout).ConfigureAwait(true);
            await engine.StopSwarmAsync("用户停止").ConfigureAwait(true);

            var stopped = Assert.IsType<GoalState>(engine.CurrentState);
            Assert.Equal(GoalStatus.Paused, stopped.Status);
            var stoppedNode = stopped.SwarmNodes[0];
            Assert.Equal(GoalNodeStatus.Stopped, stoppedNode.Status);
            Assert.Equal("用户停止", stoppedNode.StopReason);
            Assert.Equal(1, stoppedNode.TurnsCompleted);
            Assert.Equal(2, stoppedNode.ConversationSnapshot.Count);
            Assert.Equal("第一轮思考", stoppedNode.ConversationSnapshot[1].Content);

            var restarted = await engine.ControlSwarmAsync(new SwarmControlRequest {
                Action = "restart",
                NodeIds = ["1号"],
                Reason = "继续",
            }).ConfigureAwait(true);
            restarted.Success.Should().BeTrue();
            restarted.AffectedNodeIds.Should().ContainSingle().Which.Should().Be("#1(work)");

            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);
            var done = Assert.IsType<GoalState>(engine.CurrentState);
            Assert.Equal(GoalStatus.Achieved, done.Status);
            Assert.Equal(GoalNodeStatus.Completed, done.SwarmNodes[0].Status);
            Assert.Equal(2, done.SwarmNodes[0].TurnsCompleted);
            Assert.Equal(4, done.SwarmNodes[0].ConversationSnapshot.Count);
            capturedOptions.Should().HaveCount(3);
            capturedOptions[2].ConversationSnapshot.Should().NotBeNull();
            capturedOptions[2].ConversationSnapshot!.Should().HaveCount(2);
            capturedOptions[2].ConversationSnapshot![1].Content.Should().Be("第一轮思考");
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SwarmControl_StopSingleNode_UnmetThenRestart_ResumesFromSnapshot() {
        var plan = new GoalSwarmPlan { Nodes = [Node("work")] };
        var (engine, capturedOptions, _) = CreateHarnessAsync(
            plan,
            (call, _, ct) => call switch {
                1 => StreamRound("阶段一产出", 10, ct),
                2 => WaitInfinite(ct),
                _ => StreamRound("阶段二产出", 10, ct),
            },
            (call, objective, _) => Task.FromResult(call switch {
                1 => GoalEvaluationResult.NotCompleted("继续"),
                _ => GoalEvaluationResult.Completed(objective.Contains("ROOT-OBJECTIVE", StringComparison.Ordinal) ? "整体通过" : "节点通过"),
            }));

        try {
            await engine.StartSwarmAsync("ROOT-OBJECTIVE", verification: "整体验证").ConfigureAwait(true);
            await WaitUntilAsync(() => engine.CurrentState?.SwarmNodes.FirstOrDefault()?.Status == GoalNodeStatus.Running
                && engine.CurrentState.SwarmNodes[0].TurnsCompleted == 1, DisposeTimeout).ConfigureAwait(true);

            var stopped = await engine.ControlSwarmAsync(new SwarmControlRequest {
                Action = "stop",
                NodeIds = ["1号"],
                Reason = "跑偏",
            }).ConfigureAwait(true);
            stopped.Success.Should().BeTrue();
            await WaitUntilAsync(() => engine.CurrentState?.Status == GoalStatus.Unmet, DisposeTimeout).ConfigureAwait(true);
            Assert.Equal(GoalNodeStatus.Stopped, engine.CurrentState!.SwarmNodes[0].Status);

            var restarted = await engine.ControlSwarmAsync(new SwarmControlRequest {
                Action = "restart",
                NodeIds = ["1号"],
            }).ConfigureAwait(true);
            restarted.Success.Should().BeTrue();
            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);
            var done = Assert.IsType<GoalState>(engine.CurrentState);
            Assert.Equal(GoalStatus.Achieved, done.Status);
            Assert.Equal(2, done.SwarmNodes[0].TurnsCompleted);
            Assert.Equal(4, done.SwarmNodes[0].ConversationSnapshot.Count);
            capturedOptions.Count.Should().BeGreaterThanOrEqualTo(3);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SwarmControl_BlockSelected_RestartAllExcept_ResumesOnlyOthers() {
        var plan = new GoalSwarmPlan { Nodes = [Node("a"), Node("b"), Node("c")] };
        var attempts = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var (engine, _, _) = CreateHarness(
            plan,
            (_, opts, ct) => {
                var attempt = attempts.AddOrUpdate(opts.Description, 1, (_, previous) => previous + 1);
                return attempt == 1 ? WaitInfinite(ct) : StreamEcho(opts, ct);
            },
            (_, objective, _) => objective.Contains("ROOT-OBJECTIVE", StringComparison.Ordinal)
                ? GoalEvaluationResult.Completed("整体通过")
                : GoalEvaluationResult.Completed("节点通过"));

        try {
            await engine.StartSwarmAsync("ROOT-OBJECTIVE", verification: "整体验证").ConfigureAwait(true);
            await WaitUntilAsync(() => engine.CurrentState?.SwarmNodes.Count == 3
                && engine.CurrentState.SwarmNodes.All(n => n.Status == GoalNodeStatus.Running), DisposeTimeout).ConfigureAwait(true);
            await engine.StopSwarmAsync("用户停止").ConfigureAwait(true);

            var blocked = await engine.ControlSwarmAsync(new SwarmControlRequest {
                Action = "block",
                NodeIds = ["2号"],
                Reason = "跑偏",
            }).ConfigureAwait(true);
            blocked.Success.Should().BeTrue();
            blocked.AffectedNodeIds.Should().ContainSingle().Which.Should().Be("#2(b)");
            engine.CurrentState!.SwarmNodes[1].IsBlocked.Should().BeTrue();
            engine.CurrentState.SwarmNodes[1].Status.Should().Be(GoalNodeStatus.Stopped);

            var restarted = await engine.ControlSwarmAsync(new SwarmControlRequest {
                Action = "restart",
                All = true,
                Except = ["2号"],
                Reason = "其他重启",
            }).ConfigureAwait(true);
            restarted.Success.Should().BeTrue();
            restarted.AffectedNodeIds.Should().BeEquivalentTo(["#1(a)", "#3(c)"]);

            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);
            var done = Assert.IsType<GoalState>(engine.CurrentState);
            Assert.Equal(GoalStatus.Achieved, done.Status);
            Assert.Equal(GoalNodeStatus.Completed, done.SwarmNodes[0].Status);
            Assert.Equal(GoalNodeStatus.Completed, done.SwarmNodes[2].Status);
            Assert.True(done.SwarmNodes[1].IsBlocked);
            Assert.Equal(GoalNodeStatus.Stopped, done.SwarmNodes[1].Status);
            attempts["swarm-b-round"].Should().Be(1);
            attempts["swarm-a-round"].Should().Be(2);
            attempts["swarm-c-round"].Should().Be(2);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SwarmLoop_StatusTransitions_RunningCommunicatingCompleted() {
        var plan = new GoalSwarmPlan { Nodes = [Node("work")] };
        var enteredEvaluator = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseEvaluator = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (engine, _, _) = CreateHarnessAsync(
            plan,
            (_, _, ct) => StreamRound("思考产出", 10, ct),
            async (call, objective, _) => {
                if (call == 1) {
                    enteredEvaluator.TrySetResult(true);
                    await releaseEvaluator.Task.ConfigureAwait(true);
                    return GoalEvaluationResult.Completed("节点通过");
                }
                return GoalEvaluationResult.Completed(objective.Contains("ROOT-OBJECTIVE", StringComparison.Ordinal) ? "整体通过" : "节点通过");
            });

        try {
            await engine.StartSwarmAsync("ROOT-OBJECTIVE", verification: "整体验证").ConfigureAwait(true);
            await enteredEvaluator.Task.WaitAsync(DisposeTimeout).ConfigureAwait(true);
            var state = Assert.IsType<GoalState>(engine.CurrentState);
            Assert.Equal(GoalNodeStatus.Communicating, state.SwarmNodes[0].Status);
            Assert.Equal(AgentId.From("swarm-test-agent"), state.SwarmNodes[0].AgentId);
            Assert.Equal(2, state.SwarmNodes[0].ConversationSnapshot.Count);
            releaseEvaluator.TrySetResult(true);
            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);
            Assert.Equal(GoalNodeStatus.Completed, engine.CurrentState!.SwarmNodes[0].Status);
        } finally {
            releaseEvaluator.TrySetResult(true);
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