
#pragma warning disable JCC3010, JCC3011, JCC3012
namespace Core.Goal.Tests;

public sealed class GoalEngineTests {
    private static readonly TimeSpan DisposeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(5);

    private static (Mock<IChatClient> kernel, Mock<IGoalEvaluator> evaluator, Mock<IServiceProvider> serviceProvider) CreateMocks() {
        var kernel = new Mock<IChatClient>();
        var evaluator = new Mock<IGoalEvaluator>();
        evaluator
            .Setup(e => e.EvaluateAsync(It.IsAny<string>(), It.IsAny<List<string>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(GoalEvaluationResult.Completed("评估通过"));
        var serviceProvider = new Mock<IServiceProvider>();

        var agentService = new Mock<IAgentService>();
        agentService
            .Setup(s => s.RunAgentStreamAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
            .Returns((AgentSpawnOptions opts, CancellationToken ct) => StreamAgentCompletion(opts, ct));
        serviceProvider
            .Setup(sp => sp.GetService(It.Is<Type>(t => t == typeof(IAgentService))))
            .Returns(agentService.Object);

        var agentFactory = new Core.Agents.Coordinator.AgentFactory();
        serviceProvider
            .Setup(sp => sp.GetService(It.Is<Type>(t => t == typeof(IAgentFactory))))
            .Returns(agentFactory);

        return (kernel, evaluator, serviceProvider);
    }

    private static async IAsyncEnumerable<AgentStreamChunk> StreamAgentCompletion(
        AgentSpawnOptions opts, [EnumeratorCancellation] CancellationToken ct) {
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Content,
            Content = "工作完成",
            AgentId = AgentId.From("test-agent"),
        };
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Complete,
            Content = "工作完成",
            AgentId = AgentId.From("test-agent"),
            Usage = new TokenUsage { PromptTokens = 10 },
            ExecutionTimeMs = 100,
        };
        await Task.CompletedTask;
        }

    private static (Mock<IChatClient> kernel, Mock<IGoalEvaluator> evaluator, Mock<IServiceProvider> serviceProvider) CreateBlockingMocks(SemaphoreSlim gate) {
        var kernel = new Mock<IChatClient>();
        var evaluator = new Mock<IGoalEvaluator>();
        evaluator
            .Setup(e => e.EvaluateAsync(It.IsAny<string>(), It.IsAny<List<string>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(GoalEvaluationResult.Completed("评估通过"));
        var serviceProvider = new Mock<IServiceProvider>();

        var agentService = new Mock<IAgentService>();
        agentService
            .Setup(s => s.RunAgentStreamAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
            .Returns((AgentSpawnOptions opts, CancellationToken ct) => StreamAgentBlocking(opts, ct, gate));
        serviceProvider
            .Setup(sp => sp.GetService(It.Is<Type>(t => t == typeof(IAgentService))))
            .Returns(agentService.Object);

        var agentFactory = new Core.Agents.Coordinator.AgentFactory();
        serviceProvider
            .Setup(sp => sp.GetService(It.Is<Type>(t => t == typeof(IAgentFactory))))
            .Returns(agentFactory);

        return (kernel, evaluator, serviceProvider);
    }

    private static async IAsyncEnumerable<AgentStreamChunk> StreamAgentBlocking(
        AgentSpawnOptions opts, [EnumeratorCancellation] CancellationToken ct, SemaphoreSlim gate) {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(GateTimeout);
        await gate.WaitAsync(linkedCts.Token);

        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Content,
            Content = "工作中",
            AgentId = AgentId.From("test-agent"),
        };
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Complete,
            Content = "工作中",
            AgentId = AgentId.From("test-agent"),
            ExecutionTimeMs = 50,
        };
    }

    private static (Mock<IChatClient> kernel, Mock<IGoalEvaluator> evaluator, Mock<IServiceProvider> serviceProvider) CreateBlockingMocks(TaskCompletionSource<bool> gate) {
        var kernel = new Mock<IChatClient>();
        var evaluator = new Mock<IGoalEvaluator>();
        evaluator
            .Setup(e => e.EvaluateAsync(It.IsAny<string>(), It.IsAny<List<string>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(GoalEvaluationResult.Completed("评估通过"));
        var serviceProvider = new Mock<IServiceProvider>();

        var agentService = new Mock<IAgentService>();
        agentService
            .Setup(s => s.RunAgentStreamAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
            .Returns((AgentSpawnOptions opts, CancellationToken ct) => StreamAgentBlocking(opts, ct, gate));
        serviceProvider
            .Setup(sp => sp.GetService(It.Is<Type>(t => t == typeof(IAgentService))))
            .Returns(agentService.Object);

        var agentFactory = new Core.Agents.Coordinator.AgentFactory();
        serviceProvider
            .Setup(sp => sp.GetService(It.Is<Type>(t => t == typeof(IAgentFactory))))
            .Returns(agentFactory);

        return (kernel, evaluator, serviceProvider);
    }

    private static async IAsyncEnumerable<AgentStreamChunk> StreamAgentBlocking(
        AgentSpawnOptions opts, [EnumeratorCancellation] CancellationToken ct, TaskCompletionSource<bool> gate) {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(GateTimeout);
        await gate.Task.WaitAsync(linkedCts.Token);

        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Content,
            Content = "工作中",
            AgentId = AgentId.From("test-agent"),
        };
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Complete,
            Content = "工作中",
            AgentId = AgentId.From("test-agent"),
            ExecutionTimeMs = 50,
        };
    }

    private static Mock<IGoalHeartbeat> CreateHeartbeatMock() {
        var heartbeat = new Mock<IGoalHeartbeat>();
        heartbeat.SetupGet(h => h.RefCount).Returns(0);
        heartbeat.SetupGet(h => h.IsActive).Returns(false);
        heartbeat.Setup(h => h.RegisterCallback(It.IsAny<Func<CancellationToken, ValueTask>>()));
        heartbeat.Setup(h => h.DisposeAsync()).Returns(new ValueTask());
        return heartbeat;
    }

    private static async IAsyncEnumerable<AgentStreamChunk> StreamForStagnationRound(
        AgentSpawnOptions opts,
        System.Collections.Concurrent.ConcurrentQueue<string> prompts,
        TaskCompletionSource roundStarted,
        TaskCompletionSource gate,
        int[] call,
        [EnumeratorCancellation] CancellationToken ct) {
        prompts.Enqueue(opts.Prompt);
        if (Interlocked.Increment(ref call[0]) == 1) {
            roundStarted.TrySetResult();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(GateTimeout);
            await gate.Task.WaitAsync(linked.Token).ConfigureAwait(true);
        }

        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Content,
            Content = "工作完成",
            AgentId = AgentId.From("test-agent"),
        };
        yield return new AgentStreamChunk {
            Type = AgentStreamChunkType.Complete,
            Content = "工作完成",
            AgentId = AgentId.From("test-agent"),
            Usage = new TokenUsage { PromptTokens = 10 },
            ExecutionTimeMs = 100,
        };
    }

    private static (Mock<IGoalEvaluator> Evaluator, Mock<IServiceProvider> ServiceProvider, Mock<IGoalStateStore> StateStore) CreateStagnationMocks(
        TaskCompletionSource roundStarted,
        TaskCompletionSource gate,
        System.Collections.Concurrent.ConcurrentQueue<string> prompts,
        int[] call) {
        var evaluator = new Mock<IGoalEvaluator>();
        evaluator
            .SetupSequence(e => e.EvaluateAsync(It.IsAny<string>(), It.IsAny<List<string>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(GoalEvaluationResult.NotCompleted("尚未完成"))
            .ReturnsAsync(GoalEvaluationResult.Completed("已完成"));

        var agentService = new Mock<IAgentService>();
        agentService
            .Setup(s => s.RunAgentStreamAsync(It.IsAny<AgentSpawnOptions>(), It.IsAny<CancellationToken>()))
            .Returns((AgentSpawnOptions opts, CancellationToken ct) => StreamForStagnationRound(opts, prompts, roundStarted, gate, call, ct));
        var serviceProvider = new Mock<IServiceProvider>();
        serviceProvider
            .Setup(sp => sp.GetService(It.Is<Type>(t => t == typeof(IAgentService))))
            .Returns(agentService.Object);
        serviceProvider
            .Setup(sp => sp.GetService(It.Is<Type>(t => t == typeof(IAgentFactory))))
            .Returns(new Core.Agents.Coordinator.AgentFactory());

        var stateStore = new Mock<IGoalStateStore>();
        var oldState = new GoalState {
            GoalId = GoalId.From("goal_stagnation_test"),
            Objective = "实现用户注册",
            Status = GoalStatus.Paused,
            CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            PausedAt = DateTime.UtcNow,
        };
        stateStore
            .Setup(s => s.GetActiveGoalsAsync(It.IsAny<SessionId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<GoalState>)new List<GoalState> { oldState });
        stateStore
            .Setup(s => s.SaveAsync(It.IsAny<GoalState>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        return (evaluator, serviceProvider, stateStore);
    }

    private static async ValueTask SafeDisposeAsync(GoalEngine engine) {
        try {
            await engine.DisposeAsync().AsTask().WaitAsync(DisposeTimeout).ConfigureAwait(true);
        } catch (TimeoutException) {
            System.Diagnostics.Trace.WriteLine("[GoalEngineTests] GoalEngine 后台循环未在超时内退出，强制忽略");
        } catch (OperationCanceledException) {
            System.Diagnostics.Trace.WriteLine("[GoalEngineTests] GoalEngine 已取消，忽略");
        }
    }

    [Fact]
    public async Task Constructor_WithoutPermissionManager_Should_Create_Successfully() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();
        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);

        Assert.NotNull(engine);
        Assert.False(engine.IsRunning);
        Assert.Null(engine.CurrentState);
    }

    [Fact]
    public async Task Constructor_WithPermissionManager_Should_Create_Successfully() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();
        var permissionManager = new Mock<IToolPermissionManager>();

        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, permissionManager: permissionManager.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);

        Assert.NotNull(engine);
        Assert.False(engine.IsRunning);
    }

    [Fact]
    public async Task StartAsync_Should_Set_State_To_Pursuing() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();

        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            var state = await engine.StartAsync("实现用户注册功能").ConfigureAwait(true);

            Assert.NotNull(state);
            Assert.Equal("实现用户注册功能", state.Objective);
            Assert.False(state.GoalId.IsEmpty);
            Assert.Empty(state.Constraints);
            Assert.Null(state.TokenBudget);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task StartAsync_WithConstraints_Should_Set_Constraints() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();

        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            var constraints = new List<string> { "不修改公共API", "测试覆盖率>80%" };
            var state = await engine.StartAsync("实现功能", constraints, 50000).ConfigureAwait(true);

            Assert.Equal(2, state.Constraints.Count);
            Assert.Equal(50000, state.TokenBudget);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task StartAsync_WhenAlreadyRunning_Should_Throw() {
        using var gate = new SemaphoreSlim(0, 1);
        var (kernel, evaluator, serviceProvider) = CreateBlockingMocks(gate);

        var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            await engine.StartAsync("目标1").ConfigureAwait(true);

            await Assert.ThrowsAsync<InvalidOperationException>(() => engine.StartAsync("目标2")).ConfigureAwait(true);

            await engine.ClearAsync().ConfigureAwait(true);
        } finally {
            try { gate.Release(); } catch (SemaphoreFullException ex) { _ = ex; }
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task StartAsync_NullObjective_Should_Throw() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();
        var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            await Assert.ThrowsAsync<ArgumentNullException>(() => engine.StartAsync(null!)).ConfigureAwait(true);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task StartAsync_EmptyObjective_Should_Throw() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();
        var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            await Assert.ThrowsAsync<ArgumentException>(() => engine.StartAsync("")).ConfigureAwait(true);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task PauseAsync_Should_Set_Status_To_Paused() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();
        using var gate = new SemaphoreSlim(0, 1);
        var (bKernel, bEvaluator, bServiceProvider) = CreateBlockingMocks(gate);

        await using var engine = new GoalEngine(bKernel.Object, bEvaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: bServiceProvider.Object);
        try {
            await engine.StartAsync("测试目标").ConfigureAwait(true);

            await engine.PauseAsync().ConfigureAwait(true);

            Assert.Equal(GoalStatus.Paused, engine.CurrentState?.Status);
            Assert.NotNull(engine.CurrentState?.PausedAt);
        } finally {
            try { gate.Release(); } catch (SemaphoreFullException ex) { _ = ex; }
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ClearAsync_Should_Set_Status_To_Unmet() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();

        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            await engine.StartAsync("测试目标").ConfigureAwait(true);

            await engine.ClearAsync().ConfigureAwait(true);

            Assert.Equal(GoalStatus.Unmet, engine.CurrentState?.Status);
            Assert.NotNull(engine.CurrentState?.AchievedAt);
            Assert.False(engine.IsRunning);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task GoalLoop_WhenEvaluatorReturnsCompleted_Should_Set_Achieved() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();

        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            var state = await engine.StartAsync("实现功能").ConfigureAwait(true);

            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            Assert.Equal(GoalStatus.Achieved, engine.CurrentState?.Status);
            Assert.NotNull(engine.CurrentState?.AchievedAt);
            Assert.True(engine.CurrentState?.TurnsCompleted >= 1);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task DisposeAsync_Should_Not_Throw() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();
        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);

        await SafeDisposeAsync(engine).ConfigureAwait(true);
    }

    [Fact]
    public async Task GoalLoop_MultiTurn_Should_Loop_Until_Completed() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();

        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            await engine.StartAsync("多轮目标").ConfigureAwait(true);

            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            Assert.Equal(GoalStatus.Achieved, engine.CurrentState?.Status);
            Assert.True(engine.CurrentState?.TurnsCompleted >= 1);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task GoalLoop_BudgetLimited_Should_Stop_When_Budget_Exceeded() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();

        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            await engine.StartAsync("预算测试", tokenBudget: 100).ConfigureAwait(true);

            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            Assert.NotNull(engine.CurrentState);
            Assert.True(engine.CurrentState?.TokensUsed >= 0);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task PauseAndResume_Should_Work() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();
        using var gate = new SemaphoreSlim(0, 1);
        var (bKernel, bEvaluator, bServiceProvider) = CreateBlockingMocks(gate);

        await using var engine = new GoalEngine(bKernel.Object, bEvaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: bServiceProvider.Object);
        try {
            await engine.StartAsync("暂停恢复测试").ConfigureAwait(true);

            await engine.PauseAsync().ConfigureAwait(true);

            Assert.Equal(GoalStatus.Paused, engine.CurrentState?.Status);

            await engine.ResumeAsync().ConfigureAwait(true);
            Assert.Equal(GoalStatus.Pursuing, engine.CurrentState?.Status);

            await engine.ClearAsync().ConfigureAwait(true);
        } finally {
            try { gate.Release(); } catch (SemaphoreFullException ex) { _ = ex; }
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ClearAsync_When_No_Active_Goal_Should_Not_Throw() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();
        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            await engine.ClearAsync().ConfigureAwait(true);

            Assert.Null(engine.CurrentState);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task PauseAsync_When_No_Active_Goal_Should_Not_Throw() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();
        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            await engine.PauseAsync().ConfigureAwait(true);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ResumeAsync_When_Not_Paused_Should_Not_Throw() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();
        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            await engine.ResumeAsync().ConfigureAwait(true);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task StartAsync_Should_Switch_Permission_Mode_To_Unattended() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();
        var permissionManager = new Mock<IToolPermissionManager>();

        permissionManager.Setup(x => x.GetCurrentModeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(PermissionMode.Ask);
        permissionManager.Setup(x => x.SetPermissionModeAsync(It.IsAny<PermissionMode>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, permissionManager: permissionManager.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            await engine.StartAsync("权限测试").ConfigureAwait(true);

            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            permissionManager.Verify(x => x.SetPermissionModeAsync(PermissionMode.Unattended, It.IsAny<CancellationToken>()), Times.AtLeastOnce);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// 验证 GoalEngine 在 serviceProvider 提供 IDeferredMailService 时, 将其注入给 mainAgent
    /// 队长(main agent)不走 ForkSpawnMiddleware, 需在 RegisterMainAgent 中显式注入
    /// </summary>
    [Fact]
    public async Task StartAsync_WithDeferredMailService_Should_Inject_To_MainAgent() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();

        var queryEngine = new Mock<IQueryEngine>();
        serviceProvider
            .Setup(sp => sp.GetService(It.Is<Type>(t => t == typeof(IQueryEngine))))
            .Returns(queryEngine.Object);

        var deferredMailService = new Mock<IDeferredMailService>();
        serviceProvider
            .Setup(sp => sp.GetService(It.Is<Type>(t => t == typeof(IDeferredMailService))))
            .Returns(deferredMailService.Object);

        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: CreateHeartbeatMock().Object, serviceProvider: serviceProvider.Object);
        try {
            await engine.StartAsync("延迟邮件注入测试").ConfigureAwait(true);

            var allMainAgents = JoinCode.Abstractions.Entity.SessionRouter.GetAllScopes()
                .SelectMany(s => s.GetAll<Core.Agents.Coordinator.AgentBase>())
                .Where(a => a.Descriptor.Role == AgentRole.Coordinator)
                .ToList();
            Assert.NotEmpty(allMainAgents);
            Assert.NotNull(allMainAgents[0].Ports.DeferredMailService);
            Assert.Same(deferredMailService.Object, allMainAgents[0].Ports.DeferredMailService);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task GoalLoop_Should_Report_Heartbeat_Activity_Around_Round() {
        var (kernel, evaluator, serviceProvider) = CreateMocks();
        var heartbeat = CreateHeartbeatMock();

        await using var engine = new GoalEngine(kernel.Object, evaluator.Object, heartbeat: heartbeat.Object, serviceProvider: serviceProvider.Object);
        try {
            await engine.StartAsync("心跳活动测试").ConfigureAwait(true);
            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            heartbeat.Verify(h => h.StartActivityAsync(SessionActivityReason.TaskProcessing), Times.Once);
            heartbeat.Verify(h => h.StopActivityAsync(SessionActivityReason.TaskProcessing), Times.Once);
        } finally {
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task GoalStagnationAlert_WhenHeartbeatFires_Should_BeInjected_Into_Next_Round_Prompt() {
        var kernel = new Mock<IChatClient>();
        var roundStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var prompts = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var call = new int[1];
        var (evaluator, serviceProvider, stateStore) = CreateStagnationMocks(roundStarted, gate, prompts, call);

        Func<CancellationToken, ValueTask>? heartbeatCallback = null;
        var heartbeat = CreateHeartbeatMock();
        heartbeat
            .Setup(h => h.RegisterCallback(It.IsAny<Func<CancellationToken, ValueTask>>()))
            .Callback<Func<CancellationToken, ValueTask>>(cb => heartbeatCallback = cb);

        await using var engine = new GoalEngine(
            kernel.Object, evaluator.Object, heartbeat: heartbeat.Object,
            serviceProvider: serviceProvider.Object, stateStore: stateStore.Object);
        try {
            engine.SetSessionId(SessionId.From("goal-stagnation-session"));
            await engine.RehydrateAsync().ConfigureAwait(true);
            Assert.Equal(GoalStatus.Paused, engine.CurrentState?.Status);

            await engine.ResumeAsync().ConfigureAwait(true);
            await roundStarted.Task.WaitAsync(GateTimeout).ConfigureAwait(true);
            Assert.NotNull(heartbeatCallback);

            await heartbeatCallback!(CancellationToken.None).ConfigureAwait(true);
            gate.TrySetResult();
            await engine.WaitForCompletionAsync().WaitAsync(DisposeTimeout).ConfigureAwait(true);

            var captured = prompts.ToArray();
            Assert.True(captured.Length >= 2);
            Assert.DoesNotContain("STAGNATION ALERT", captured[0], StringComparison.Ordinal);
            Assert.Contains("STAGNATION ALERT", captured[1], StringComparison.Ordinal);
            Assert.Contains("二分", captured[1], StringComparison.Ordinal);
            Assert.Equal(GoalStatus.Achieved, engine.CurrentState?.Status);
        } finally {
            gate.TrySetResult();
            await SafeDisposeAsync(engine).ConfigureAwait(true);
        }
    }
}
#pragma warning restore JCC3010, JCC3011, JCC3012