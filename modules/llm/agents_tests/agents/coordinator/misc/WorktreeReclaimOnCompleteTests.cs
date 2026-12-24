namespace JoinCode.Agents.Tests.Coordinator.Misc;

/// <summary>
/// 子代理自然结束自动回收 worktree（TASK346）— foreground 流式/同步生成路径在任务结束后调用
/// CleanupWorktreeAsync(OnTaskComplete)（无变更删除、有变更保留）；关闭开关则保持仅显式 worktree_remove 语义。
/// </summary>
[Collection("WorktreeReclaimFlags")]
public sealed class WorktreeReclaimOnCompleteTests {
    private const string CompleteEnv = "JCC_WORKTREE_RECLAIM_ON_COMPLETE";

    [Fact]
    public async Task RunAgentStream_ReclaimsWorktree_WhenFlagOn() {
        var (service, worktreeManager, agent) = CreateService();
        using var _ = Flag("true");

        await foreach (var chunk in service.RunAgentStreamAsync(NewOptions())) { }

        worktreeManager.Verify(
            w => w.CleanupWorktreeAsync(AgentId.From(agent.Object.ObjectId.UniqueId), WorktreeCleanupMode.OnTaskComplete, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task RunAgentStream_SkipsReclaim_WhenFlagOff() {
        var (service, worktreeManager, _) = CreateService();
        using var _ = Flag("false");

        await foreach (var chunk in service.RunAgentStreamAsync(NewOptions())) { }

        worktreeManager.Verify(
            w => w.CleanupWorktreeAsync(It.IsAny<AgentId>(), It.IsAny<WorktreeCleanupMode>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task SpawnAgentSync_ReclaimsWorktree_WhenFlagOn() {
        var (service, worktreeManager, agent) = CreateService();
        using var _ = Flag("true");

        await service.SpawnAgentAsync(NewOptions());

        worktreeManager.Verify(
            w => w.CleanupWorktreeAsync(AgentId.From(agent.Object.ObjectId.UniqueId), WorktreeCleanupMode.OnTaskComplete, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    private static AgentSpawnOptions NewOptions() => new() { Description = "子任务", Prompt = "检查 README" };

    private static (AgentServiceImpl Service, Mock<IAgentWorktreeManager> WorktreeManager, Mock<IAgent> Agent) CreateService() {
        var objectId = new ObjectId(ObjectType.Agent);
        var agent = new Mock<IAgent>();
        agent.SetupGet(a => a.ObjectId).Returns(objectId);
        agent.SetupGet(a => a.Descriptor).Returns(new AgentProfile { Task = "子任务", Name = "worker" });
        agent.SetupGet(a => a.Options).Returns(new SubAgentOptions());
        agent.Setup(a => a.ExecuteStreamAsync(It.IsAny<CancellationToken>())).Returns(EmptyStream());

        var lifecycle = new Mock<IAgentLifecycleManager>();
        lifecycle.Setup(l => l.ExecuteAsync(It.IsAny<IAgent>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubAgentResult { AgentId = AgentId.From(objectId.UniqueId), IsSuccess = true, Output = "ok" });

        var worktreeManager = new Mock<IAgentWorktreeManager>();
        worktreeManager.Setup(w => w.CleanupWorktreeAsync(It.IsAny<AgentId>(), It.IsAny<WorktreeCleanupMode>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(WorktreeCleanupDetail.SuccessfullyRemoved);

        var pipeline = new MiddlewarePipeline<UnifiedSpawnContext>(
            [new StubSpawnMiddleware(agent.Object)], onError: (_, _) => { });

        var service = new AgentServiceImpl(
            lifecycle.Object,
            new Mock<IAgentDefinitionProvider>().Object,
            new Mock<IAgentRoleRegistry>().Object,
            pipeline,
            new AgentServiceDependencies { WorktreeManager = worktreeManager.Object });
        return (service, worktreeManager, agent);
    }

    private static async IAsyncEnumerable<AgentStreamChunk> EmptyStream() {
        await Task.Yield();
        yield return new AgentStreamChunk { Type = AgentStreamChunkType.Content, Content = "ok", AgentId = AgentId.From("agent-test") };
        yield break;
    }

    private static FlagScope Flag(string value) => new(value);

    private sealed class StubSpawnMiddleware(IAgent agent) : IMiddleware<UnifiedSpawnContext> {
        public Task InvokeAsync(UnifiedSpawnContext context, MiddlewareDelegate<UnifiedSpawnContext> next, CancellationToken ct) {
            context.Agent = agent;
            return next(context, ct);
        }
    }

    private sealed class FlagScope : IDisposable {
        private readonly string? _original;
        private int _disposed;

        public FlagScope(string value) {
            _original = Environment.GetEnvironmentVariable(CompleteEnv);
            Environment.SetEnvironmentVariable(CompleteEnv, value);
        }

        public void Dispose() {
            if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
            Environment.SetEnvironmentVariable(CompleteEnv, _original);
        }
    }
}
