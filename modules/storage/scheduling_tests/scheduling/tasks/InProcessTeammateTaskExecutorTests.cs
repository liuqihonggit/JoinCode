// JCC1018 豁免: 本测试以 Windows 路径字面量为被测数据（Windows 形态行为/守护判定/端点解析等），
// 被测对象即 Windows 路径语义，非跨平台误用 — 新增跨平台匹配测试请用 Path.Combine(GetTempPath()) 构造。
#pragma warning disable JCC1018
﻿
namespace Sync.Tests.Scheduling.Tasks;

public class InProcessTeammateTaskExecutorTests {
    private readonly Mock<IAgentLifecycleManager> _lifecycleManagerMock;
    private readonly Mock<IMailbox> _messageBrokerMock;
    private readonly InProcessTeammateTaskExecutor _executor;

    public InProcessTeammateTaskExecutorTests() {
        _lifecycleManagerMock = new Mock<IAgentLifecycleManager>();
        _messageBrokerMock = new Mock<IMailbox>();
        _executor = new InProcessTeammateTaskExecutor(
            _lifecycleManagerMock.Object,
            _messageBrokerMock.Object,
            NullLogger<InProcessTeammateTaskExecutor>.Instance);
    }

    [Fact]
    public async Task ExecuteTeammateAsync_SuccessfulAgentExecution_ShouldReturnSuccessResult() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Test task" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        var agentResult = new SubAgentResult {
            AgentId = AgentId.From("agent-1"),
            IsSuccess = true,
            Output = "Task completed successfully"
        };

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(agentResult);
        _lifecycleManagerMock
            .Setup(x => x.DisposeAgentAsync(AgentId.From(agent.ObjectId.UniqueId), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var definition = new InProcessTeammateDefinition {
            TaskId = TaskId.From("tm-001"),
            TeammateId = TeammateId.From("teammate-1"),
            Task = "Do something"
        };

        var result = await _executor.ExecuteTeammateAsync(definition).ConfigureAwait(true);

        result.IsSuccess.Should().BeTrue();
        result.TaskId.Value.Should().Be("tm-001");
        result.AgentId.Should().Be(AgentId.From("teammate-1"));
        result.Output.Should().Be("Task completed successfully");
    }

    [Fact]
    public async Task ExecuteTeammateAsync_FailedAgentExecution_ShouldReturnFailureResult() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Failing task" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        var agentResult = new SubAgentResult {
            AgentId = AgentId.From("agent-2"),
            IsSuccess = false,
            Output = "",
            Error = "Agent failed"
        };

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(agentResult);
        _lifecycleManagerMock
            .Setup(x => x.DisposeAgentAsync(AgentId.From(agent.ObjectId.UniqueId), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var definition = new InProcessTeammateDefinition {
            TaskId = TaskId.From("tm-002"),
            TeammateId = TeammateId.From("teammate-2"),
            Task = "Fail task"
        };

        var result = await _executor.ExecuteTeammateAsync(definition).ConfigureAwait(true);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Agent failed");
    }

    [Fact]
    public async Task ExecuteTeammateAsync_NullDefinition_ShouldThrowArgumentNullException() {
        var act = () => _executor.ExecuteTeammateAsync(null!);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(true);
    }

    [Fact]
    public async Task ExecuteTeammateAsync_ShouldRegisterAndUnregisterMessageBroker() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Task" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        var agentResult = new SubAgentResult {
            AgentId = AgentId.From("agent-3"),
            IsSuccess = true,
            Output = "Done"
        };

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(agentResult);
        _lifecycleManagerMock
            .Setup(x => x.DisposeAgentAsync(AgentId.From(agent.ObjectId.UniqueId), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var definition = new InProcessTeammateDefinition {
            TaskId = TaskId.From("tm-003"),
            TeammateId = TeammateId.From("teammate-3"),
            Task = "Task"
        };

        await _executor.ExecuteTeammateAsync(definition).ConfigureAwait(true);

        _messageBrokerMock.Verify(x => x.RegisterAgent(AgentId.From("teammate-3"), It.IsAny<SessionId?>()), Times.Once);
        _messageBrokerMock.Verify(x => x.UnregisterAgent(AgentId.From("teammate-3")), Times.Once);
    }

    [Fact]
    public async Task GetActiveTeammatesAsync_NoActiveTeammates_ShouldReturnEmptyList() {
        var teammates = await _executor.GetActiveTeammatesAsync().ConfigureAwait(true);

        teammates.Should().BeEmpty();
    }

    [Fact]
    public async Task SendMessageToTeammateAsync_ShouldDelegateToBroker() {
        var message = new AgentMsg {
            FromAgentId = AgentId.From("coordinator"),
            ToAgentId = AgentId.From("teammate-1"),
            MessageType = "text",
            Content = "Hello"
        };

        _messageBrokerMock
            .Setup(x => x.SendAsync(AgentId.From("teammate-1"), message, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var result = await _executor.SendMessageToTeammateAsync(TeammateId.From("teammate-1"), message).ConfigureAwait(true);

        result.Should().BeTrue();
        _messageBrokerMock.Verify(x => x.SendAsync(AgentId.From("teammate-1"), message, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task StopTeammateAsync_NonExistentTeammate_ShouldNotThrow() {
        var act = () => _executor.StopTeammateAsync(TeammateId.From("nonexistent"));

        await act.Should().NotThrowAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task ExecuteTeammateAsync_ContinuousMode_FailureThenRetry_ShouldContinueLoop() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        await using var agent = new AgentBase(new AgentCreateContext { Task = "Continuous task" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        var successResult = new SubAgentResult {
            AgentId = AgentId.From("agent-c"),
            IsSuccess = true,
            Output = "ok"
        };

        var executeCallCount = 0;
        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(It.IsAny<IAgent>(), It.IsAny<CancellationToken>()))
            .Returns(() => {
                var n = Interlocked.Increment(ref executeCallCount);
                if (n == 1) {
                    return Task.FromException<SubAgentResult>(new InvalidOperationException("simulated failure"));
                }
                return Task.FromResult(successResult);
            });
        _lifecycleManagerMock
            .Setup(x => x.DisposeAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var definition = new InProcessTeammateDefinition {
            TaskId = TaskId.From("tm-ct"),
            TeammateId = TeammateId.From("teammate-ct"),
            Task = "Continuous task",
            ContinuousMode = true
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await _executor.ExecuteTeammateAsync(definition, cts.Token).ConfigureAwait(true);

        result.IsSuccess.Should().BeTrue("continuous mode 应立即返回 success");

        var deadline = DateTime.UtcNow.AddSeconds(4);
        while (executeCallCount < 2 && DateTime.UtcNow < deadline) {
            await Task.Delay(100).ConfigureAwait(true);
        }

        await _executor.StopTeammateAsync(TeammateId.From("teammate-ct")).ConfigureAwait(true);

        executeCallCount.Should().BeGreaterThanOrEqualTo(2, "第一次失败后循环应重试而非退出");
    }

    [Fact]
    public async Task InterruptTeammateAsync_WhenTeammateNotExists_ShouldReturnFalse() {
        var result = await _executor.InterruptTeammateAsync(TeammateId.From("nonexistent")).ConfigureAwait(true);

        result.Should().BeFalse();
    }

    [Fact]
    public async Task InterruptTeammateAsync_WhenTeammateWorking_ShouldCancelWorkTokenButNotLifecycle() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        await using var agent = new AgentBase(new AgentCreateContext { Task = "Interrupt test" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        var workCancelledTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(It.IsAny<IAgent>(), It.IsAny<CancellationToken>()))
            .Returns(async (IAgent _, CancellationToken ct) => {
                try {
                    await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(true);
                    return new SubAgentResult { AgentId = AgentId.From("agent-i"), IsSuccess = true, Output = "done" };
                } catch (OperationCanceledException) {
                    workCancelledTcs.TrySetResult(true);
                    throw;
                }
            });
        _lifecycleManagerMock
            .Setup(x => x.DisposeAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var definition = new InProcessTeammateDefinition {
            TaskId = TaskId.From("tm-int"),
            TeammateId = TeammateId.From("teammate-int"),
            Task = "Interrupt test",
            ContinuousMode = true
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await _executor.ExecuteTeammateAsync(definition, cts.Token).ConfigureAwait(true);

        await Task.Delay(300).ConfigureAwait(true);

        var result = await _executor.InterruptTeammateAsync(TeammateId.From("teammate-int")).ConfigureAwait(true);

        result.Should().BeTrue();

        var workCancelled = await workCancelledTcs.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(true);
        workCancelled.Should().BeTrue();

        var active = await _executor.GetActiveTeammatesAsync().ConfigureAwait(true);
        active.Should().Contain(TeammateId.From("teammate-int"));

        await _executor.StopTeammateAsync(TeammateId.From("teammate-int")).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetActiveTeammateSnapshotsAsync_WhenTeammateActive_ShouldReturnSnapshotWithTaskAndParent() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        await using var agent = new AgentBase(new AgentCreateContext { Task = "Snapshot task" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(It.IsAny<IAgent>(), It.IsAny<CancellationToken>()))
            .Returns(async (IAgent _, CancellationToken ct) => {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(true);
                return new SubAgentResult { AgentId = AgentId.From("agent-s"), IsSuccess = true, Output = "done" };
            });
        _lifecycleManagerMock
            .Setup(x => x.DisposeAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var definition = new InProcessTeammateDefinition {
            TaskId = TaskId.From("tm-snap"),
            TeammateId = TeammateId.From("teammate-snap"),
            Task = "Snapshot task description",
            ContinuousMode = true,
            ParentSessionId = SessionId.From("parent-session-1")
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await _executor.ExecuteTeammateAsync(definition, cts.Token).ConfigureAwait(true);

        await Task.Delay(200).ConfigureAwait(true);

        var snapshots = await _executor.GetActiveTeammateSnapshotsAsync().ConfigureAwait(true);
        var snap = snapshots.FirstOrDefault(s => s.TeammateId == TeammateId.From("teammate-snap"));

        snap.Should().NotBeNull();
        snap!.Task.Should().Be("Snapshot task description");
        snap.ParentSessionId.Should().Be(SessionId.From("parent-session-1"));

        await _executor.StopTeammateAsync(TeammateId.From("teammate-snap")).ConfigureAwait(true);
    }

    [Fact]
    public async Task ExecuteTeammateAsync_WithWorktreeIsolation_ShouldCreateWorktreeAndCleanupOnExit() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Worktree task" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubAgentResult { AgentId = AgentId.From("agent-wt"), IsSuccess = true, Output = "done" });
        _lifecycleManagerMock
            .Setup(x => x.DisposeAgentAsync(AgentId.From(agent.ObjectId.UniqueId), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var worktreeServiceMock = new Mock<IAgentWorktreeService>();

        var wtSession = new AgentWorktreeSession {
            AgentId = AgentId.From(agent.ObjectId.UniqueId),
            OriginalCwd = DirectoryPath.From("D:\\repo"),
            WorktreePath = DirectoryPath.From("D:\\repo\\.worktrees\\agent-wt"),
            BranchName = GitBranchName.Parse("wt/agent-wt"),
            GitRootPath = DirectoryPath.From("D:\\repo"),
            CreatedAt = DateTime.UtcNow
        };

        var worktreeManagerMock = new Mock<IAgentWorktreeManager>();
        worktreeManagerMock
            .Setup(x => x.CreateWorktreeForAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(wtSession);
        worktreeManagerMock
            .Setup(x => x.CleanupWorktreeAsync(It.IsAny<AgentId>(), It.IsAny<WorktreeCleanupMode>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WorktreeCleanupDetail.SuccessfullyRemoved);

        await using var executor = new InProcessTeammateTaskExecutor(
            _lifecycleManagerMock.Object,
            _messageBrokerMock.Object,
            NullLogger<InProcessTeammateTaskExecutor>.Instance,
            worktreeService: worktreeServiceMock.Object,
            worktreeManager: worktreeManagerMock.Object);

        var definition = new InProcessTeammateDefinition {
            TaskId = TaskId.From("tm-wt"),
            TeammateId = TeammateId.From("teammate-wt"),
            Task = "Worktree task",
            IsolationMode = AgentIsolationMode.Worktree
        };

        var result = await executor.ExecuteTeammateAsync(definition).ConfigureAwait(true);

        result.IsSuccess.Should().BeTrue();
        worktreeManagerMock.Verify(x => x.CreateWorktreeForAgentAsync(AgentId.From(agent.ObjectId.UniqueId), It.IsAny<CancellationToken>()), Times.Once);
        worktreeManagerMock.Verify(x => x.CleanupWorktreeAsync(AgentId.From(agent.ObjectId.UniqueId), It.IsAny<WorktreeCleanupMode>(), It.IsAny<CancellationToken>()), Times.Once);
        agent.Options.WorktreePath.Should().Be(wtSession.WorktreePath.Value);
        agent.Options.WorktreeBranch.Should().Be("wt/agent-wt");
    }

    [Fact]
    public async Task ExecuteTeammateAsync_WithWorktreeCreationFailure_ShouldDegradeToNormalMode() {
        var queryEngineMock = new Mock<JoinCode.Abstractions.Interfaces.IQueryEngine>();
        var agent = new AgentBase(new AgentCreateContext { Task = "Degrade task" }, options: null, queryEngine: queryEngineMock.Object, logger: null);

        _lifecycleManagerMock
            .Setup(x => x.SpawnSubAgentAsync(It.IsAny<string>(), It.IsAny<SubAgentOptions>(), It.IsAny<CancellationToken>(), It.IsAny<SessionId?>()))
            .ReturnsAsync(agent);
        _lifecycleManagerMock
            .Setup(x => x.ExecuteAsync(agent, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubAgentResult { AgentId = AgentId.From("agent-deg"), IsSuccess = true, Output = "ok" });
        _lifecycleManagerMock
            .Setup(x => x.DisposeAgentAsync(AgentId.From(agent.ObjectId.UniqueId), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var worktreeServiceMock = new Mock<IAgentWorktreeService>();
        worktreeServiceMock
            .Setup(x => x.CreateAgentWorktreeAsync(It.IsAny<AgentId>(), It.IsAny<string?>(), It.IsAny<WorktreeOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WorktreeCreateResult.FailureResult("disk full"));

        var worktreeManagerMock = new Mock<IAgentWorktreeManager>();
        worktreeManagerMock
            .Setup(x => x.CreateWorktreeForAgentAsync(It.IsAny<AgentId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AgentWorktreeSession?)null);
        worktreeManagerMock
            .Setup(x => x.CleanupWorktreeAsync(It.IsAny<AgentId>(), It.IsAny<WorktreeCleanupMode>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WorktreeCleanupDetail.NotIsolated);

        await using var executor = new InProcessTeammateTaskExecutor(
            _lifecycleManagerMock.Object,
            _messageBrokerMock.Object,
            NullLogger<InProcessTeammateTaskExecutor>.Instance,
            worktreeService: worktreeServiceMock.Object,
            worktreeManager: worktreeManagerMock.Object);

        var definition = new InProcessTeammateDefinition {
            TaskId = TaskId.From("tm-deg"),
            TeammateId = TeammateId.From("teammate-deg"),
            Task = "Degrade task",
            IsolationMode = AgentIsolationMode.Worktree
        };

        var result = await executor.ExecuteTeammateAsync(definition).ConfigureAwait(true);

        result.IsSuccess.Should().BeTrue("worktree 创建失败应降级为正常模式而非失败");
        agent.Options.WorktreePath.Should().BeNull();
    }
}