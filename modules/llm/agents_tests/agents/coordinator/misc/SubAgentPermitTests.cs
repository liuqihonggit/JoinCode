namespace JoinCode.Agents.Tests.Coordinator.Misc;

/// <summary>执行许可统一测试 — AgentServiceImpl 与共享 PermitPool 同一并发上限（F01）。</summary>
public sealed class SubAgentPermitTests {
    [Fact]
    public async Task SpawnAgentAsync_WaitsForSharedPermit_ThenCompletes() {
        await using var pool = new SubAgentSpawnPermitPool(new SubAgentConcurrencyOptions { MaxConcurrentSpawns = 1 });
        using var held = await pool.AcquireAsync();
        var (service, lifecycle, _) = CreateService(pool);

        var spawnTask = service.SpawnAgentAsync(new AgentSpawnOptions { Description = "子任务", Prompt = "检查 README" });
        await Task.Delay(80);
        Assert.False(spawnTask.IsCompleted, "共享许可被占用时不得绕开 PermitPool 启动子代理");

        held.Dispose();
        var info = await spawnTask.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.NotNull(info);
        Assert.StartsWith("agent-", info.Id, StringComparison.Ordinal);
        lifecycle.Verify(l => l.ExecuteAsync(It.IsAny<IAgent>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PermitPool_Resize_ChangesCapacity() {
        await using var pool = new SubAgentSpawnPermitPool(new SubAgentConcurrencyOptions { MaxConcurrentSpawns = 1 });
        using var first = await pool.AcquireAsync();
        // 直接在测试线程发起等待（不走 Task.Run）：CI 线程池繁忙时排队延迟会误触发下面的超时守卫
        var second = pool.AcquireAsync().AsTask();
        await Task.Delay(50);
        Assert.False(second.IsCompleted, "容量已满时第二次获取应排队等待");

        pool.UpdateConcurrencyOptions(new SubAgentConcurrencyOptions { MaxConcurrentSpawns = 2 });
        using var secondLease = await second.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(2, pool.Capacity);
    }

    [Fact]
    public async Task PermitPool_UsesSmallerOfSpawnAndExecutionLimits() {
        await using var pool = new SubAgentSpawnPermitPool(new SubAgentConcurrencyOptions { MaxConcurrentSpawns = 8, MaxConcurrentExecutions = 2 });
        Assert.Equal(2, pool.Capacity);
        pool.UpdateConcurrencyOptions(new SubAgentConcurrencyOptions { MaxConcurrentSpawns = 5, MaxConcurrentExecutions = 3 });
        Assert.Equal(3, pool.Capacity);
        pool.UpdateConcurrencyOptions(new SubAgentConcurrencyOptions { MaxConcurrentSpawns = 2, MaxConcurrentExecutions = 9 });
        Assert.Equal(2, pool.Capacity);
    }

    [Fact]
    public async Task WaitForAgentAsync_MapsTokensUsedFromSubAgentResult() {
        await using var pool = new SubAgentSpawnPermitPool(new SubAgentConcurrencyOptions { MaxConcurrentSpawns = 1 });
        var (service, _, _) = CreateService(pool, tokensUsed: 123);
        var info = await service.SpawnAgentAsync(new AgentSpawnOptions { Description = "子任务", Prompt = "检查 README" });
        var result = await service.WaitForAgentAsync(AgentId.From(info.Id));
        Assert.Equal(123, result.TokensUsed);
    }

    private static (AgentServiceImpl Service, Mock<IAgentLifecycleManager> Lifecycle, Mock<IAgent> Agent) CreateService(ISubAgentSpawnPermit permit, int tokensUsed = 0) {
        var objectId = new ObjectId(ObjectType.Agent);
        var agent = new Mock<IAgent>();
        agent.SetupGet(a => a.ObjectId).Returns(objectId);
        agent.SetupGet(a => a.Descriptor).Returns(new AgentProfile { Task = "子任务", Name = "worker" });
        agent.SetupGet(a => a.Options).Returns(new SubAgentOptions());

        var lifecycle = new Mock<IAgentLifecycleManager>();
        lifecycle.Setup(l => l.ExecuteAsync(It.IsAny<IAgent>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubAgentResult { AgentId = AgentId.From(objectId.UniqueId), IsSuccess = true, Output = "ok", TokensUsed = tokensUsed });

        var pipeline = new MiddlewarePipeline<UnifiedSpawnContext>(
            [new StubSpawnMiddleware(agent.Object)], onError: (_, _) => { });
        var service = new AgentServiceImpl(
            lifecycle.Object,
            new Mock<IAgentDefinitionProvider>().Object,
            new Mock<IAgentRoleRegistry>().Object,
            pipeline,
            new AgentServiceDependencies(),
            spawnPermit: permit);
        return (service, lifecycle, agent);
    }

    private sealed class StubSpawnMiddleware(IAgent agent) : IMiddleware<UnifiedSpawnContext> {
        public Task InvokeAsync(UnifiedSpawnContext context, MiddlewareDelegate<UnifiedSpawnContext> next, CancellationToken ct) {
            context.Agent = agent;
            return next(context, ct);
        }
    }
}