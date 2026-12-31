
namespace Core.Tests.Agents.Coordinator;

public class AgentCoordinatorExtendedTests : IAsyncLifetime {
    private readonly Mock<IQueryEngine> _queryEngineMock;
    private readonly Mock<IAgentLifecycleManager> _lifecycleManagerMock;
    private readonly Mock<IAgentWorktreeManager> _worktreeManagerMock;
    private readonly Mock<IMailbox> _messageBrokerMock;
    private readonly Mock<IAgentExecutionEngine> _executionEngineMock;
    private readonly AgentCoordinator _coordinator;

    public AgentCoordinatorExtendedTests() {
        _queryEngineMock = new Mock<IQueryEngine>();
        _lifecycleManagerMock = new Mock<IAgentLifecycleManager>();
        _worktreeManagerMock = new Mock<IAgentWorktreeManager>();
        _messageBrokerMock = new Mock<IMailbox>();
        _executionEngineMock = new Mock<IAgentExecutionEngine>();

        var spawnPipeline = new MiddlewarePipeline<UnifiedSpawnContext>(
            [new ActionMiddleware<UnifiedSpawnContext>(async (ctx, next, ct) =>
            {
                ctx.Agent = await _lifecycleManagerMock.Object.SpawnSubAgentAsync(ctx.Task, ctx.SubOptions, ct);
                ctx.ExecutionContext = new AgentExecutionContext
                {
                    AgentId = ctx.AgentId,
                    Task = ctx.Task,
                    SpawnedAt = JoinCode.Abstractions.Clock.SystemClockService.Instance.GetUtcNow(),
                    RetryCount = 0
                };
                await next(ctx, ct);
            })], onError: (_, _) => { });

        var disposePipeline = new MiddlewarePipeline<AgentDisposeContext>(
            [new ActionMiddleware<AgentDisposeContext>(async (ctx, next, ct) =>
            {
                await _lifecycleManagerMock.Object.DisposeAgentAsync(ctx.AgentId, ct);
                _messageBrokerMock.Object.UnregisterAgent(ctx.AgentId);
                if (_worktreeManagerMock.Object.IsWorktreeIsolationEnabled)
                {
                    await _worktreeManagerMock.Object.CleanupWorktreeAsync(ctx.AgentId, cancellationToken: ct);
                }
                await next(ctx, ct);
            })], onError: (_, _) => { });

        _coordinator = new AgentCoordinator(
            new AgentCoreDependencies(
                _lifecycleManagerMock.Object,
                _worktreeManagerMock.Object,
                _messageBrokerMock.Object,
                _executionEngineMock.Object,
                new AgentStateMachine()),
            JoinCode.Abstractions.Clock.SystemClockService.Instance,
            disposePipeline,
            spawnPipeline,
            logger: NullLogger<AgentCoordinator>.Instance);
    }

    [Fact]
    public async Task SpawnSubAgentAsync_ShouldCreateAgentWithUniqueId() {
        await using var agent1 = new AgentBase(new AgentCreateContext { Task = "Task 1" }, options: null, queryEngine: _queryEngineMock.Object, logger: null);
        await using var agent2 = new AgentBase(new AgentCreateContext { Task = "Task 2" }, options: null, queryEngine: _queryEngineMock.Object, logger: null);

        _lifecycleManagerMock.SetupSequence(x => x.SpawnSubAgentAsync(It.IsAny<string>(), null, default, It.IsAny<SessionId?>()))
            .ReturnsAsync(agent1)
            .ReturnsAsync(agent2);

        var result1 = await _coordinator.SpawnSubAgentAsync("Task 1").ConfigureAwait(true);
        var result2 = await _coordinator.SpawnSubAgentAsync("Task 2").ConfigureAwait(true);

        result1.ObjectId.Should().NotBe(result2.ObjectId);
    }

    [Fact]
    public async Task SpawnSubAgentsAsync_BatchCreation_ShouldCreateAllAgents() {
        var tasks = new[] { "Task 1", "Task 2", "Task 3" };

        for (var i = 0; i < tasks.Length; i++) {
            var task = tasks[i];
            await using var agent = new AgentBase(new AgentCreateContext { Task = task }, options: null, queryEngine: _queryEngineMock.Object, logger: null);
            _lifecycleManagerMock.Setup(x => x.SpawnSubAgentAsync(task, null, default, It.IsAny<SessionId?>()))
                .ReturnsAsync(agent);
        }

        var result = await _coordinator.SpawnSubAgentsAsync(tasks).ConfigureAwait(true);

        result.Should().HaveCount(3);
    }

    [Fact]
    public async Task GetStateReport_ShouldReturnCorrectCounts() {
        // Arrange
        var report = new AgentStateReport {
            TotalAgents = 5,
            PendingCount = 2,
            RunningCount = 2,
            CompletedCount = 1,
            FailedCount = 0,
            CancelledCount = 0
        };

        _lifecycleManagerMock.Setup(x => x.GetStateReportAsync(default)).ReturnsAsync(report);

        // Act
        var result = await _coordinator.GetStateReportAsync().ConfigureAwait(true);

        // Assert
        result.TotalAgents.Should().Be(5);
        result.PendingCount.Should().Be(2);
        result.RunningCount.Should().Be(2);
        result.CompletedCount.Should().Be(1);
    }

    [Fact]
    public async Task CancelAll_ShouldCancelAllAgents() {
        // Act
        await _coordinator.CancelAllAsync().ConfigureAwait(true);

        // Assert
        _lifecycleManagerMock.Verify(x => x.CancelAllAsync(default), Times.Once);
    }

    [Fact]
    public async Task GetRunningAgents_ShouldReturnOnlyRunningAgents() {
        // Arrange
        var runningAgents = new List<RunningAgentInfo>
        {
            new() { Id = "agent-1", Description = "Task 1", Role = AgentRole.Executor, Variant = ExecutorVariant.Code },
            new() { Id = "agent-2", Description = "Task 2", Role = AgentRole.Executor, Variant = ExecutorVariant.Code }
        };

        _lifecycleManagerMock.Setup(x => x.GetRunningAgentsAsync(default)).ReturnsAsync(runningAgents);

        // Act
        var result = await _coordinator.GetRunningAgentsAsync().ConfigureAwait(true);

        // Assert
        result.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetCoordinatorReport_ShouldMapStateReportCorrectly() {
        // Arrange
        var stateReport = new AgentStateReport {
            TotalAgents = 3,
            PendingCount = 1,
            RunningCount = 1,
            CompletedCount = 1,
            FailedCount = 0,
            CancelledCount = 0,
            Agents = new List<AgentStateInfo>
            {
                new() { AgentId = AgentId.From("agent-1"), Task = "Task 1", CurrentState = TaskExecutionStatus.Pending },
                new() { AgentId = AgentId.From("agent-2"), Task = "Task 2", CurrentState = TaskExecutionStatus.Running },
                new() { AgentId = AgentId.From("agent-3"), Task = "Task 3", CurrentState = TaskExecutionStatus.Completed }
            }
        };

        _lifecycleManagerMock.Setup(x => x.GetStateReportAsync(default)).ReturnsAsync(stateReport);

        // Act
        var report = await _coordinator.GetStateReportAsync().ConfigureAwait(true);

        // Assert
        report.TotalAgents.Should().Be(3);
        report.PendingCount.Should().Be(1);
        report.RunningCount.Should().Be(1);
        report.CompletedCount.Should().Be(1);
        report.Agents.Should().HaveCount(3);
    }

    [Fact]
    public async Task PauseResumeAgent_ShouldChangeTaskExecutionStatus() {
        // Arrange
        var agentId = AgentId.From("test-agent");
        _lifecycleManagerMock.Setup(x => x.PauseAgentAsync(agentId, default)).ReturnsAsync(true);
        _lifecycleManagerMock.Setup(x => x.ResumeAgentAsync(agentId, default)).ReturnsAsync(true);

        // Act & Assert
        (await _coordinator.PauseAgentAsync(agentId).ConfigureAwait(true)).Should().BeTrue();
        (await _coordinator.ResumeAgentAsync(agentId).ConfigureAwait(true)).Should().BeTrue();
    }

    [Fact]
    public async Task CancelAgent_ShouldCancelSpecificAgent() {
        // Arrange
        var agentId = AgentId.From("test-agent");
        _lifecycleManagerMock.Setup(x => x.CancelAgentAsync(agentId, default)).ReturnsAsync(true);

        // Act
        var result = await _coordinator.CancelAgentAsync(agentId).ConfigureAwait(true);

        // Assert
        result.Should().BeTrue();
        _lifecycleManagerMock.Verify(x => x.CancelAgentAsync(agentId, default), Times.Once);
    }

    [Fact]
    public async Task RetryAsync_ShouldRetryFailedAgent() {
        // Arrange - 需要先创建Agent以建立执行上下文
        await using var agent = new AgentBase(new AgentCreateContext { Task = "Task" }, options: null, queryEngine: _queryEngineMock.Object, logger: null);
        var agentId = AgentId.From(agent.ObjectId.UniqueId);
        var expectedResult = new SubAgentResult { AgentId = agentId, IsSuccess = true, Output = "Success" };

        _lifecycleManagerMock.Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), null, default, It.IsAny<SessionId?>())).ReturnsAsync(agent);
        _worktreeManagerMock.Setup(x => x.IsWorktreeIsolationEnabled).Returns(false);
        _lifecycleManagerMock.Setup(x => x.RetryAsync(agentId, default)).ReturnsAsync(expectedResult);

        // 先创建Agent以建立执行上下文
        await _coordinator.SpawnSubAgentAsync("Task").ConfigureAwait(true);

        // Act
        var result = await _coordinator.RetryAsync(agentId).ConfigureAwait(true);

        // Assert
        result.Should().Be(expectedResult);
    }

    [Fact]
    public async Task GetResult_ShouldReturnAgentResult() {
        // Arrange
        var agentId = AgentId.From("test-agent");
        var expectedResult = new SubAgentResult { AgentId = agentId, IsSuccess = true, Output = "Output" };

        _lifecycleManagerMock.Setup(x => x.GetResultAsync(agentId, default)).ReturnsAsync(expectedResult);

        // Act
        var result = await _coordinator.GetResultAsync(agentId).ConfigureAwait(true);

        // Assert
        result.Should().Be(expectedResult);
    }

    [Fact]
    public async Task GetAllResults_ShouldReturnAllAgentResults() {
        // Arrange
        var results = new Dictionary<string, SubAgentResult> {
            ["agent-1"] = new() { AgentId = AgentId.From("agent-1"), IsSuccess = true, Output = "Output 1" },
            ["agent-2"] = new() { AgentId = AgentId.From("agent-2"), IsSuccess = false, Output = "Output 2" }
        };

        _lifecycleManagerMock.Setup(x => x.GetAllResultsAsync(default)).ReturnsAsync(results);

        // Act
        var result = await _coordinator.GetAllResultsAsync().ConfigureAwait(true);

        // Assert
        result.Should().HaveCount(2);
    }

    [Fact]
    public async Task DisposeAgentAsync_ShouldCleanupResources() {
        // Arrange
        var agentId = AgentId.From("test-agent");
        _worktreeManagerMock.Setup(x => x.IsWorktreeIsolationEnabled).Returns(true);
        _worktreeManagerMock.Setup(x => x.CleanupWorktreeAsync(agentId, It.IsAny<WorktreeCleanupMode>(), default))
            .ReturnsAsync(WorktreeCleanupDetail.SuccessfullyRemoved);

        // Act
        await _coordinator.DisposeAgentAsync(agentId).ConfigureAwait(true);

        // Assert
        _messageBrokerMock.Verify(x => x.UnregisterAgent(agentId), Times.Once);
        _worktreeManagerMock.Verify(x => x.CleanupWorktreeAsync(agentId, It.IsAny<WorktreeCleanupMode>(), default), Times.Once);
        _lifecycleManagerMock.Verify(x => x.DisposeAgentAsync(agentId, default), Times.Once);
    }

    [Fact]
    public async Task DisposeAgentAsync_WhenWorktreeDisabled_ShouldNotCleanupWorktree() {
        // Arrange
        var agentId = AgentId.From("test-agent");
        _worktreeManagerMock.Setup(x => x.IsWorktreeIsolationEnabled).Returns(false);

        // Act
        await _coordinator.DisposeAgentAsync(agentId).ConfigureAwait(true);

        // Assert
        _messageBrokerMock.Verify(x => x.UnregisterAgent(agentId), Times.Once);
        _worktreeManagerMock.Verify(x => x.CleanupWorktreeAsync(agentId), Times.Never);
        _lifecycleManagerMock.Verify(x => x.DisposeAgentAsync(agentId, default), Times.Once);
    }

    [Fact]
    public async Task ExecuteParallelAsync_ShouldExecuteAgentsInParallel() {
        // Arrange
        var agents = new List<AgentBase>();
        var expectedResults = new List<SubAgentResult>();

        _executionEngineMock.Setup(x => x.ExecuteParallelAsync(agents, null, default))
            .ReturnsAsync(expectedResults);

        // Act
        var results = await _coordinator.ExecuteParallelAsync(agents).ConfigureAwait(true);

        // Assert
        results.Should().BeEquivalentTo(expectedResults);
    }

    [Fact]
    public async Task ExecuteSequentialAsync_ShouldExecuteAgentsSequentially() {
        // Arrange
        var agents = new List<AgentBase>();
        var expectedResults = new List<SubAgentResult>();

        _executionEngineMock.Setup(x => x.ExecuteSequentialAsync(agents, default))
            .ReturnsAsync(expectedResults);

        // Act
        var results = await _coordinator.ExecuteSequentialAsync(agents).ConfigureAwait(true);

        // Assert
        results.Should().BeEquivalentTo(expectedResults);
    }

    [Fact]
    public async Task SendMessageAsync_ShouldSendMessageToAgent() {
        // Arrange
        await using var agent = new AgentBase(new AgentCreateContext { Task = "Task" }, options: null, queryEngine: _queryEngineMock.Object, logger: null);
        var agentId = AgentId.From(agent.ObjectId.UniqueId);
        var message = new AgentMsg { FromAgentId = AgentId.From("sender"), ToAgentId = agentId, MessageType = "text", Content = "Hello" };
        agent.Status = TaskExecutionStatus.Running;

        _lifecycleManagerMock.Setup(x => x.GetAgentAsync(agentId, default)).ReturnsAsync(agent);
        _messageBrokerMock.Setup(x => x.SendAsync(agentId, message, default)).ReturnsAsync(true);

        // Act
        var result = await _coordinator.SendMessageAsync(agentId, message).ConfigureAwait(true);

        // Assert
        result.Should().BeTrue();
    }

    [Fact]
    public async Task BroadcastAsync_ShouldBroadcastMessageToAllAgents() {
        // Arrange
        var message = new AgentMsg { FromAgentId = AgentId.From("sender"), ToAgentId = AgentId.From("broadcast"), MessageType = "text", Content = "Hello everyone" };

        // Act
        await _coordinator.BroadcastAsync(message).ConfigureAwait(true);

        // Assert
        _messageBrokerMock.Verify(x => x.BroadcastAsync(message, default), Times.Once);
    }

    private static AgentWorktreeSession CreateTestWorktreeSession(AgentId agentId, string worktreePath) {
        return new AgentWorktreeSession {
            AgentId = agentId,
            WorktreePath = DirectoryPath.From(worktreePath),
            OriginalCwd = DirectoryPath.From("/original"),
            BranchName = GitBranchName.Parse($"agent-{agentId}"),
            GitRootPath = DirectoryPath.From("/git/root"),
            CreatedAt = DateTime.UtcNow
        };
    }

    [Fact]
    public async Task GetWorktreeSession_ShouldReturnWorktreeSession() {
        // Arrange
        var agentId = AgentId.From("test-agent");
        var expectedSession = CreateTestWorktreeSession(agentId, "/path/to/worktree");

        _worktreeManagerMock.Setup(x => x.GetWorktreeSessionAsync(agentId, default)).ReturnsAsync(expectedSession);

        // Act
        var session = await _coordinator.GetWorktreeSessionAsync(agentId).ConfigureAwait(true);

        // Assert
        session.Should().Be(expectedSession);
    }

    [Fact]
    public async Task GetAllWorktreeSessions_ShouldReturnAllSessions() {
        // Arrange
        var sessions = new Dictionary<string, AgentWorktreeSession> {
            ["agent-1"] = CreateTestWorktreeSession(AgentId.From("agent-1"), "/path/1"),
            ["agent-2"] = CreateTestWorktreeSession(AgentId.From("agent-2"), "/path/2")
        };

        _worktreeManagerMock.Setup(x => x.GetAllWorktreeSessionsAsync(default)).ReturnsAsync(sessions);

        // Act
        var result = await _coordinator.GetAllWorktreeSessionsAsync().ConfigureAwait(true);

        // Assert
        result.Should().HaveCount(2);
    }

    [Fact]
    public async Task StopAgentAsync_ShouldStopRunningAgent() {
        // Arrange
        await using var agent = new AgentBase(new AgentCreateContext { Task = "Task" }, options: null, queryEngine: _queryEngineMock.Object, logger: null);
        var agentId = AgentId.From(agent.ObjectId.UniqueId);
        agent.Status = TaskExecutionStatus.Running;

        _lifecycleManagerMock.Setup(x => x.GetAgentAsync(agentId, default)).ReturnsAsync(agent);
        _lifecycleManagerMock.Setup(x => x.CancelAgentAsync(agentId, default)).ReturnsAsync(true);

        // Act
        var result = await _coordinator.StopAgentAsync(agentId).ConfigureAwait(true);

        // Assert
        result.Should().BeTrue();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() {
        await _coordinator.DisposeSafeAsync();
    }
}

sealed file class ActionMiddleware<TContext>(Func<TContext, MiddlewareDelegate<TContext>, CancellationToken, Task> invoke) : IMiddleware<TContext> {
    public Task InvokeAsync(TContext context, MiddlewareDelegate<TContext> next, CancellationToken ct) => invoke(context, next, ct);
}