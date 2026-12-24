namespace Core.Goal.Tests;

/// <summary>
/// GoalEngine 直接轮询闭环测试 — 每轮动态注入、评估器反馈续轮、预算耗尽收口、暂停取消与恢复。
/// </summary>
public sealed class GoalEngineLoopTests {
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
            System.Diagnostics.Trace.WriteLine("[GoalEngineLoopTests] GoalEngine 后台循环未在超时内退出");
        } catch (OperationCanceledException) {
        }
    }

    private static async IAsyncEnumerable<AgentStreamChunk> StreamRound(
        string text,
        int tokens,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) {
        await Task.CompletedTask;
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Content,
            Content = text,
            AgentId = AgentId.From("goal-test-agent"),
        };
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Complete,
            Content = text,
            AgentId = AgentId.From("goal-test-agent"),
            Usage = new TokenUsage { PromptTokens = tokens },
            ExecutionTimeMs = 10,
        };
        if (ct.IsCancellationRequested)
            yield break;
    }

    private static (GoalEngine Engine, Mock<IAgentService> AgentService, Mock<IGoalEvaluator> Evaluator, List<AgentSpawnOptions> CapturedOptions, List<(string Objective, List<string> Constraints, string Output)> Evaluations) CreateHarness(
        Func<int, AgentSpawnOptions, CancellationToken, IAsyncEnumerable<AgentStreamChunk>> streamFactory,
        Func<int, string, GoalEvaluationResult> evaluate) {
        var capturedOptions = new List<AgentSpawnOptions>();
        var evaluations = new List<(string Objective, List<string> Constraints, string Output)>();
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
            .Setup(e => e.EvaluateAsync(It.IsAny<string>(), It.IsAny<List<string>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string objective, List<string> constraints, string output, CancellationToken ct) => {
                _ = ct;
                evaluations.Add((objective, [.. constraints], output));
                var call = Interlocked.Increment(ref evalCall);
                return evaluate(call, output);
            });

        var serviceProvider = new Mock<IServiceProvider>();
        serviceProvider
            .Setup(sp => sp.GetService(It.Is<Type>(t => t == typeof(IAgentService))))
            .Returns(agentService.Object);

        var engine = new GoalEngine(
            new Mock<IChatClient>().Object,
            evaluator.Object,
            heartbeat: CreateHeartbeatMock().Object,
            serviceProvider: serviceProvider.Object);
        return (engine, agentService, evaluator, capturedOptions, evaluations);
    }

    [Fact]
    public async Task GoalLoop_InjectsContextAndEvaluatorFeedback_ThenClosesOnCompletion() {
        var (engine, _, _, capturedOptions, evaluations) = CreateHarness(
            (round, _, ct) => StreamRound($"第{round}轮产出", 10, ct),
            (call, _) => call == 1
                ? GoalEvaluationResult.NotCompleted("缺少单元测试证据")
                : GoalEvaluationResult.Completed("验证通过"));

        try {
            var started = await engine.StartAsync(
                "实现功能",
                constraints: ["不改公共API"],
                tokenBudget: 1000,
                verification: "运行测试通过").ConfigureAwait(true);
            Assert.Equal("运行测试通过", started.Verification);

            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            var state = Assert.IsType<GoalState>(engine.CurrentState);
            Assert.Equal(GoalStatus.Achieved, state.Status);
            Assert.NotNull(state.AchievedAt);
            Assert.Equal(2, state.TurnsCompleted);
            Assert.Equal(20, state.TokensUsed);
            Assert.Equal("验证通过", state.LastEvaluation?.Reason);

            Assert.Equal(2, capturedOptions.Count);
            var first = capturedOptions[0];
            first.Role.Should().Be(AgentRole.Executor);
            first.Variant.Should().Be(ExecutorVariant.Code);
            first.GoalId.Should().Be(started.GoalId);
            first.FreshContext.Should().BeTrue();
            first.PermissionMode.Should().Be("unattended", "目标轮次以无人值守权限运行，不能因等待授权卡住");
            first.TokenBudget.Should().Be(1000);
            first.Prompt.Should().Contain("第 1 轮")
                .And.Contain("实现功能")
                .And.Contain("运行测试通过")
                .And.Contain("- 不改公共API")
                .And.Contain("无（首轮开始）")
                .And.Contain("不得更改、稀释或转向其他任务目标");
            capturedOptions[1].TokenBudget.Should().Be(990, "第二轮只带剩余 Token 预算");
            capturedOptions[1].Prompt.Should().Contain("第 2 轮")
                .And.Contain("缺少单元测试证据", "上一轮评估反馈必须进入下一轮注入");

            Assert.Equal(2, evaluations.Count);
            evaluations[0].Objective.Should().Contain("实现功能")
                .And.Contain("Verification:\n运行测试通过");
            evaluations[0].Constraints.Should().Equal("不改公共API");
            evaluations[0].Output.Should().Be("第1轮产出");
            evaluations[1].Output.Should().Be("第2轮产出");
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task GoalLoop_BudgetExhausted_StopsAsBudgetLimited() {
        var (engine, agentService, _, capturedOptions, evaluations) = CreateHarness(
            (_, _, ct) => StreamRound("推进中", 30, ct),
            (_, _) => GoalEvaluationResult.NotCompleted("仍需继续"));

        try {
            await engine.StartAsync("预算测试", tokenBudget: 25).ConfigureAwait(true);

            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            var state = Assert.IsType<GoalState>(engine.CurrentState);
            Assert.Equal(GoalStatus.BudgetLimited, state.Status);
            Assert.Equal(1, state.TurnsCompleted);
            Assert.Equal(30, state.TokensUsed);
            Assert.IsType<GoalEvaluationResult>(state.LastEvaluation).Reason.Should().Contain("Token 预算耗尽: 30/25");
            capturedOptions.Should().HaveCount(1, "预算耗尽的下一轮开始时不再 spawn 代理");
            agentService.Verify(s => s.RunAgentStreamAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()), Times.Once);
            evaluations.Should().HaveCount(1, "预算耗尽后不再调用评估器");
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task GoalLoop_PauseCancelsInFlightRound_ResumeStartsFreshLoop() {
        var firstStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var neverRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        async IAsyncEnumerable<AgentStreamChunk> PauseThenResumeStream(
            int call, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) {
            if (call == 1) {
                firstStarted.TrySetResult(true);
                try {
                    await neverRelease.Task.WaitAsync(ct);
                } catch (OperationCanceledException) {
                    firstCancelled.TrySetResult(true);
                    throw;
                }
            }
            await foreach (var chunk in StreamRound("恢复后产出", 10, ct))
                yield return chunk;
        }

        var (engine, _, _, capturedOptions, _) = CreateHarness(
            (call, _, ct) => PauseThenResumeStream(call, ct),
            (_, _) => GoalEvaluationResult.Completed("恢复后达成"));

        try {
            await engine.StartAsync("暂停恢复测试", tokenBudget: 1000, verification: "检查输出").ConfigureAwait(true);
            await firstStarted.Task.WaitAsync(DisposeTimeout).ConfigureAwait(true);

            await engine.PauseAsync().ConfigureAwait(true);
            Assert.Equal(GoalStatus.Paused, engine.CurrentState?.Status);
            await firstCancelled.Task.WaitAsync(DisposeTimeout).ConfigureAwait(true);
            Assert.Equal(0, engine.CurrentState?.TurnsCompleted);

            await engine.ResumeAsync().ConfigureAwait(true);
            Assert.Equal(GoalStatus.Pursuing, engine.CurrentState?.Status);
            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            var state = Assert.IsType<GoalState>(engine.CurrentState);
            Assert.Equal(GoalStatus.Achieved, state.Status);
            Assert.Equal(1, state.TurnsCompleted);
            Assert.Equal(2, capturedOptions.Count);
            capturedOptions[0].Prompt.Should().Contain("第 1 轮");
            capturedOptions[1].Prompt.Should().Contain("第 1 轮")
                .And.Contain("检查输出", "恢复后的新循环必须重新完整注入目标上下文");
        } finally {
            neverRelease.TrySetResult(true);
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task GoalLoop_AgentFailure_ClosesHonestlyAsUnmet() {
        async IAsyncEnumerable<AgentStreamChunk> FailingStream(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct) {
            await Task.CompletedTask;
            if (DateTime.UtcNow.Year > 2000)
                throw new InvalidOperationException("模拟代理执行失败");
            yield return new AgentStreamChunk { Type = AgentStreamChunkType.Complete, AgentId = AgentId.From("goal-test-agent") };
        }

        var (engine, _, _, _, _) = CreateHarness(
            (_, _, _) => FailingStream(CancellationToken.None),
            (_, _) => GoalEvaluationResult.Completed("不应到达"));

        try {
            await engine.StartAsync("失败收口测试").ConfigureAwait(true);

            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            var state = Assert.IsType<GoalState>(engine.CurrentState);
            Assert.Equal(GoalStatus.Unmet, state.Status);
            Assert.NotNull(state.AchievedAt);
            Assert.IsType<GoalEvaluationResult>(state.LastEvaluation).Reason.Should().Contain("目标循环异常终止")
                .And.Contain("模拟代理执行失败");
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }
}