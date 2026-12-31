namespace Core.Tests.Agents.Coordinator;

public class AgentWorktreeManagerTests : IAsyncLifetime {
    private readonly Mock<IAgentWorktreeService> _worktreeServiceMock;
    private readonly Mock<IHookOrchestrator> _hookOrchestratorMock;
    private readonly AgentWorktreeManager _manager;
    private EventHandler<WorktreeEventArgs>? _onWorktreeCreated;
    private EventHandler<WorktreeEventArgs>? _onWorktreeCleaned;

    public AgentWorktreeManagerTests() {
        _worktreeServiceMock = new Mock<IAgentWorktreeService>();
        _hookOrchestratorMock = new Mock<IHookOrchestrator>();

        _manager = new AgentWorktreeManager(
            worktreeService: _worktreeServiceMock.Object,
            hookOrchestrator: _hookOrchestratorMock.Object,
            logger: NullLogger.Instance,
            enableWorktreeIsolation: true);
    }

    [Fact]
    public async Task CreateWorktreeAsync_ShouldReturnTrue_WhenServiceSucceeds() {
        var agentId = AgentId.From("test-agent-1");
        var session = CreateSession(agentId);

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));

        var result = await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);

        result.Should().BeTrue();
        _worktreeServiceMock.Verify(x => x.CreateAgentWorktreeAsync(agentId, null, null, default), Times.Once);
    }

    [Fact]
    public async Task CreateWorktreeAsync_ShouldReturnFalse_WhenServiceFails() {
        var agentId = AgentId.From("test-agent-1");

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.FailureResult("git not found"));

        var result = await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);

        result.Should().BeFalse();
    }

    [Fact]
    public async Task CreateWorktreeAsync_ShouldFireWorktreeCreatedEvent() {
        var agentId = AgentId.From("test-agent-1");
        var session = CreateSession(agentId);
        WorktreeEventArgs? firedArgs = null;
        _onWorktreeCreated = (_, args) => firedArgs = args;
        _manager.WorktreeCreated += _onWorktreeCreated;

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));

        await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);

        Assert.NotNull(firedArgs);
        firedArgs.AgentId.Should().Be(agentId);
        firedArgs.WorktreePath.Should().Be(session.WorktreePath.Value);
        firedArgs.BranchName.Should().Be(session.BranchName.Value);
    }

    [Fact]
    public async Task CreateWorktreeAsync_ShouldReturnFalse_WhenIsolationDisabled() {
        await using var manager = new AgentWorktreeManager(
            worktreeService: _worktreeServiceMock.Object,
            enableWorktreeIsolation: false);

        var result = await manager.CreateWorktreeAsync(AgentId.From("any-agent")).ConfigureAwait(true);

        result.Should().BeFalse();
    }

    [Fact]
    public async Task CleanupWorktreeAsync_ShouldRemoveUnchangedWorktree() {
        var agentId = AgentId.From("test-agent-1");
        var session = CreateSession(agentId);

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));
        session.BaseCommitSha.Should().NotBeNull();
        _worktreeServiceMock.Setup(x => x.HasUnpushedCommitsAsync(session.WorktreePath.Value, session.BaseCommitSha!.Value.Value, default))
            .ReturnsAsync(false);
        _worktreeServiceMock.Setup(x => x.HasUncommittedChangesAsync(session.WorktreePath.Value, default))
            .ReturnsAsync(false);
        _worktreeServiceMock.Setup(x => x.RemoveAgentWorktreeAsync(agentId, true, default))
            .ReturnsAsync(WorktreeCleanupResult.SuccessResult(true));

        await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);
        var result = await _manager.CleanupWorktreeAsync(agentId).ConfigureAwait(true);

        result.WasRemoved.Should().BeTrue();
        _worktreeServiceMock.Verify(x => x.RemoveAgentWorktreeAsync(agentId, true, default), Times.Once);
    }

    [Fact]
    public async Task CleanupWorktreeAsync_ShouldKeepWorktreeWithChanges() {
        var agentId = AgentId.From("test-agent-1");
        var session = CreateSession(agentId);

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));
        session.BaseCommitSha.Should().NotBeNull();
        _worktreeServiceMock.Setup(x => x.HasUnpushedCommitsAsync(session.WorktreePath.Value, session.BaseCommitSha!.Value.Value, default))
            .ReturnsAsync(true);

        await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);
        var result = await _manager.CleanupWorktreeAsync(agentId).ConfigureAwait(true);

        result.Kept.Should().BeTrue();
        result.WorktreePath.Should().Be(session.WorktreePath.Value);
        result.BranchName.Should().Be(session.BranchName.Value);
        result.Reason.Should().Be("has_changes");
        _worktreeServiceMock.Verify(x => x.RemoveAgentWorktreeAsync(It.IsAny<AgentId>(), It.IsAny<bool>(), default), Times.Never);
    }

    [Fact]
    public async Task CleanupWorktreeAsync_ShouldKeepWorktreeWithUncommittedChanges() {
        var agentId = AgentId.From("test-agent-1");
        var session = CreateSession(agentId);

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));
        session.BaseCommitSha.Should().NotBeNull();
        _worktreeServiceMock.Setup(x => x.HasUnpushedCommitsAsync(session.WorktreePath.Value, session.BaseCommitSha!.Value.Value, default))
            .ReturnsAsync(false);
        _worktreeServiceMock.Setup(x => x.HasUncommittedChangesAsync(session.WorktreePath.Value, default))
            .ReturnsAsync(true);

        await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);
        var result = await _manager.CleanupWorktreeAsync(agentId).ConfigureAwait(true);

        result.Kept.Should().BeTrue();
        result.Reason.Should().Be("has_changes");
    }

    [Fact]
    public async Task CleanupWorktreeAsync_ShouldKeepHookBasedWorktree() {
        var agentId = AgentId.From("test-agent-1");
        var session = CreateSession(agentId, hookBased: true);

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));

        await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);
        var result = await _manager.CleanupWorktreeAsync(agentId).ConfigureAwait(true);

        result.Kept.Should().BeTrue();
        result.WorktreePath.Should().Be(session.WorktreePath.Value);
        result.Reason.Should().Be("hook-based");
        _worktreeServiceMock.Verify(x => x.RemoveAgentWorktreeAsync(It.IsAny<AgentId>(), It.IsAny<bool>(), default), Times.Never);
    }

    [Fact]
    public async Task CleanupWorktreeAsync_ShouldRemoveWorktree_WhenNoChanges() {
        var agentId = AgentId.From("test-agent-1");
        var session = CreateSession(agentId);

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));
        session.BaseCommitSha.Should().NotBeNull();
        _worktreeServiceMock.Setup(x => x.HasUnpushedCommitsAsync(session.WorktreePath.Value, session.BaseCommitSha!.Value.Value, default))
            .ReturnsAsync(false);
        _worktreeServiceMock.Setup(x => x.HasUncommittedChangesAsync(session.WorktreePath.Value, default))
            .ReturnsAsync(false);
        _worktreeServiceMock.Setup(x => x.RemoveAgentWorktreeAsync(agentId, true, default))
            .ReturnsAsync(WorktreeCleanupResult.SuccessResult(true));

        await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);
        var result = await _manager.CleanupWorktreeAsync(agentId).ConfigureAwait(true);

        result.WasRemoved.Should().BeTrue();
    }

    [Fact]
    public async Task CleanupWorktreeAsync_ShouldReturnNotIsolated_WhenNoWorktreeService() {
        await using var manager = new AgentWorktreeManager(
            worktreeService: null,
            enableWorktreeIsolation: true);

        var result = await manager.CleanupWorktreeAsync(AgentId.From("any-agent")).ConfigureAwait(true);

        result.Should().Be(WorktreeCleanupDetail.NotIsolated);
    }

    [Fact]
    public async Task CleanupWorktreeAsync_ShouldReturnNoSession_WhenNoSessionExists() {
        var result = await _manager.CleanupWorktreeAsync(AgentId.From("nonexistent-agent")).ConfigureAwait(true);

        result.Should().Be(WorktreeCleanupDetail.NoSession);
    }

    [Fact]
    public async Task ForceRemoveWorktreeAsync_ShouldFireWorktreeCleanedEvent() {
        var agentId = AgentId.From("test-agent-1");
        var session = CreateSession(agentId);
        WorktreeEventArgs? cleanedArgs = null;
        _onWorktreeCleaned = (_, args) => cleanedArgs = args;
        _manager.WorktreeCleaned += _onWorktreeCleaned;

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));
        _worktreeServiceMock.Setup(x => x.RemoveAgentWorktreeAsync(agentId, true, default))
            .ReturnsAsync(WorktreeCleanupResult.SuccessResult(true));

        await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);
        await _manager.ForceRemoveWorktreeAsync(agentId).ConfigureAwait(true);

        Assert.NotNull(cleanedArgs);
        cleanedArgs.AgentId.Should().Be(agentId);
    }

    [Fact]
    public async Task GetWorktreeSessionAsync_ShouldReturnSession_AfterCreate() {
        var agentId = AgentId.From("test-agent-1");
        var session = CreateSession(agentId);

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));

        await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);
        var result = await _manager.GetWorktreeSessionAsync(agentId).ConfigureAwait(true);

        Assert.NotNull(result);
        result.AgentId.Should().Be(agentId);
    }

    [Fact]
    public async Task GetWorktreeSessionAsync_ShouldReturnNull_WhenNotCreated() {
        var result = await _manager.GetWorktreeSessionAsync(AgentId.From("nonexistent")).ConfigureAwait(true);

        result.Should().BeNull();
    }

    [Fact]
    public async Task IsWorktreeIsolationEnabled_ShouldReflectConstructorParameter() {
        await using var enabled = new AgentWorktreeManager(_worktreeServiceMock.Object, enableWorktreeIsolation: true);
        await using var disabled = new AgentWorktreeManager(_worktreeServiceMock.Object, enableWorktreeIsolation: false);

        enabled.IsWorktreeIsolationEnabled.Should().BeTrue();
        disabled.IsWorktreeIsolationEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task CreateWorktreeAsync_ShouldTriggerWorktreeCreateHook() {
        var agentId = AgentId.From("test-agent-hook");
        var session = CreateSession(agentId);

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));

        var hookResults = new List<HookResult>();
        _hookOrchestratorMock.Setup(x => x.ExecuteHooksAsync(
                HookEvent.WorktreeCreate,
                It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(),
                It.IsAny<string?>(), It.IsAny<SessionId?>(), default))
            .Returns(ToAsyncEnumerable(hookResults));

        await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);

        await WaitVerificationAsync(() => _hookOrchestratorMock.Verify(x => x.ExecuteHooksAsync(
            HookEvent.WorktreeCreate,
            It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(),
            It.IsAny<string?>(), It.IsAny<SessionId?>(), default), Times.AtLeastOnce), TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public async Task ForceRemoveWorktreeAsync_ShouldTriggerWorktreeRemoveHook() {
        var agentId = AgentId.From("test-agent-hook-remove");
        var session = CreateSession(agentId);

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));
        _worktreeServiceMock.Setup(x => x.RemoveAgentWorktreeAsync(agentId, true, default))
            .ReturnsAsync(WorktreeCleanupResult.SuccessResult(true));

        var hookResults = new List<HookResult>();
        _hookOrchestratorMock.Setup(x => x.ExecuteHooksAsync(
                HookEvent.WorktreeRemove,
                It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(),
                It.IsAny<string?>(), It.IsAny<SessionId?>(), default))
            .Returns(ToAsyncEnumerable(hookResults));

        await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);
        await _manager.ForceRemoveWorktreeAsync(agentId).ConfigureAwait(true);

        await WaitVerificationAsync(() => _hookOrchestratorMock.Verify(x => x.ExecuteHooksAsync(
            HookEvent.WorktreeRemove,
            It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(),
            It.IsAny<string?>(), It.IsAny<SessionId?>(), default), Times.AtLeastOnce), TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public async Task FullWorkflow_CreateAndCleanupUnchanged_ShouldRemoveWorktree() {
        var agentId = AgentId.From("workflow-agent");
        var session = CreateSession(agentId);

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));
        session.BaseCommitSha.Should().NotBeNull();
        _worktreeServiceMock.Setup(x => x.HasUnpushedCommitsAsync(session.WorktreePath.Value, session.BaseCommitSha!.Value.Value, default))
            .ReturnsAsync(false);
        _worktreeServiceMock.Setup(x => x.HasUncommittedChangesAsync(session.WorktreePath.Value, default))
            .ReturnsAsync(false);
        _worktreeServiceMock.Setup(x => x.RemoveAgentWorktreeAsync(agentId, true, default))
            .ReturnsAsync(WorktreeCleanupResult.SuccessResult(true));

        var created = await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);
        created.Should().BeTrue();

        var sessionAfterCreate = await _manager.GetWorktreeSessionAsync(agentId).ConfigureAwait(true);
        sessionAfterCreate.Should().NotBeNull();

        var cleanup = await _manager.CleanupWorktreeAsync(agentId).ConfigureAwait(true);
        cleanup.WasRemoved.Should().BeTrue();
    }

    [Fact]
    public async Task FullWorkflow_CreateAndCleanupWithChanges_ShouldKeepWorktree() {
        var agentId = AgentId.From("workflow-agent-changes");
        var session = CreateSession(agentId);

        _worktreeServiceMock.Setup(x => x.CreateAgentWorktreeAsync(agentId, null, null, default))
            .ReturnsAsync(WorktreeCreateResult.SuccessResult(session));
        session.BaseCommitSha.Should().NotBeNull();
        _worktreeServiceMock.Setup(x => x.HasUnpushedCommitsAsync(session.WorktreePath.Value, session.BaseCommitSha!.Value.Value, default))
            .ReturnsAsync(true);

        var created = await _manager.CreateWorktreeAsync(agentId).ConfigureAwait(true);
        created.Should().BeTrue();

        var cleanup = await _manager.CleanupWorktreeAsync(agentId).ConfigureAwait(true);
        cleanup.Kept.Should().BeTrue();
        cleanup.WorktreePath.Should().Be(session.WorktreePath.Value);
        cleanup.BranchName.Should().Be(session.BranchName.Value);
        cleanup.Reason.Should().Be("has_changes");
    }

    private static AgentWorktreeSession CreateSession(AgentId agentId, bool hookBased = false) {
        return new AgentWorktreeSession {
            AgentId = agentId,
            OriginalCwd = DirectoryPath.From("/home/user/project"),
            WorktreePath = DirectoryPath.From($"/home/user/project/.jccode/worktrees/{agentId}"),
            BranchName = GitBranchName.Parse($"agent-{agentId}"),
            GitRootPath = DirectoryPath.From("/home/user/project"),
            OriginalBranch = "main",
            BaseCommitSha = CommitSha.From("abc123def456"),
            CreatedAt = DateTime.UtcNow,
            Existed = false,
            HookBased = hookBased
        };
    }

    private sealed class NullLogger : ILogger {
        public static NullLogger Instance { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => false;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
    }

    private static async IAsyncEnumerable<T> ToAsyncEnumerable<T>(IEnumerable<T> source) {
        foreach (var item in source) {
            await Task.Yield();
            yield return item;
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() {
        if (_onWorktreeCreated is not null) _manager.WorktreeCreated -= _onWorktreeCreated;
        if (_onWorktreeCleaned is not null) _manager.WorktreeCleaned -= _onWorktreeCleaned;
        await _manager.DisposeSafeAsync();
    }

    [Fact]
    public async Task CreateWorktreeAsync_EmptyHookMessage_DoesNotDropFollowingValidResult() {
        // 回归：空串 Message 曾让 JsonDocument.Parse("") 抛异常；catch 在 foreach 外，
        // 一个空串结果会中断整个 hook 流，后续有效结果被丢弃（TASK331 §5）。
        var hookPath = "/home/user/project/.jccode/worktrees/hook-path";
        var validMessage = System.Text.Json.JsonSerializer.Serialize(
            new WorktreePathJson { WorktreePath = hookPath },
            LifecycleJsonContext.Default.WorktreePathJson);
        var hookResults = new[] {
            new HookResult { Outcome = HookOutcome.Success, Message = "" },
            new HookResult { Outcome = HookOutcome.Success, Message = validMessage },
        };
        _hookOrchestratorMock.Setup(x => x.ExecuteHooksAsync(
                HookEvent.WorktreeCreate,
                It.IsAny<Dictionary<string, System.Text.Json.JsonElement>>(),
                It.IsAny<string?>(), It.IsAny<SessionId?>(), default))
            .Returns(ToAsyncEnumerable(hookResults));

        var created = await _manager.CreateWorktreeAsync(AgentId.From("test-agent-empty-hook-msg")).ConfigureAwait(true);

        created.Should().BeTrue();
        var session = await _manager.GetWorktreeSessionAsync(AgentId.From("test-agent-empty-hook-msg")).ConfigureAwait(true);
        Assert.NotNull(session);
        session.HookBased.Should().BeTrue();
        session.WorktreePath.Should().Be(DirectoryPath.From(hookPath));
    }

    private static async Task WaitVerificationAsync(Action verify, TimeSpan perRetryTimeout) {
        for (var i = 0; i < 16; i++) {
            var deadline = DateTimeOffset.UtcNow + perRetryTimeout;
            while (DateTimeOffset.UtcNow < deadline) {
                try { verify(); return; } catch (MockException) { Console.WriteLine("Hook 尚未调用,继续轮询"); }
                await Task.Delay(10);
            }
        }
        verify();
    }
}