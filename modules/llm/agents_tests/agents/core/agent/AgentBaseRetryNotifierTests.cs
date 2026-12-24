namespace Core.Agents.Tests.Unit.Agents;

/// <summary>
/// TASK070 E2/DSG046 — AgentBase.RetryNotifier → QueryOptions.OnRetry 透传测试：
/// BuildChatOptions 是 options 组装唯一点（protected — 派生类暴露测试面）；
/// 主代理路径 SessionController 绑定 RetryNotifier 后，每次查询的 QueryOptions 携带回调。
/// </summary>
public sealed class AgentBaseRetryNotifierTests {
    /// <summary>BuildChatOptions 暴露子类（protected 测试面 — InternalsVisibleTo 不覆盖 protected）。</summary>
    private sealed class ExposedAgent : AgentBase {
        public ExposedAgent(Mock<IQueryEngine> queryEngine, SubAgentOptions? options = null)
            : base(new AgentCreateContext { Task = "task" }, options: options, queryEngine: queryEngine.Object, logger: null) { }
        public QueryOptions? ExposeBuildChatOptions() => BuildChatOptions();
    }

    [Fact]
    public async Task BuildChatOptions_WithRetryNotifier_CarriesOnRetryCallback() {
        var queryEngine = new Mock<IQueryEngine>();
        await using var agent = new ExposedAgent(queryEngine);
        Action<QueryRetryNotification> notifier = _ => { };
        agent.Ports.RetryNotifier = notifier;

        var options = agent.ExposeBuildChatOptions();

        Assert.NotNull(options);
        Assert.Same(notifier, options.OnRetry);
    }

    [Fact]
    public async Task BuildChatOptions_WithoutRetryNotifier_ReturnsNull() {
        var queryEngine = new Mock<IQueryEngine>();
        await using var agent = new ExposedAgent(queryEngine);

        var options = agent.ExposeBuildChatOptions();

        Assert.Null(options);
    }

    [Fact]
    public async Task BuildChatOptions_WithIterationHooks_CarriesInjectionAndPendingProbe() {
        var queryEngine = new Mock<IQueryEngine>();
        await using var agent = new ExposedAgent(queryEngine);
        Func<MessageList, CancellationToken, Task> injector = (_, _) => Task.CompletedTask;
        Func<bool> hasPending = () => true;
        agent.Ports.IterationStartInjector = injector;
        agent.Ports.HasPendingIterationInput = hasPending;

        var options = agent.ExposeBuildChatOptions();

        Assert.NotNull(options);
        Assert.Same(injector, options.OnIterationStart);
        Assert.Same(hasPending, options.HasPendingIterationInput);
    }

    [Fact]
    public async Task BuildChatOptions_WithOnlyPendingProbe_ReturnsOptions() {
        var queryEngine = new Mock<IQueryEngine>();
        await using var agent = new ExposedAgent(queryEngine);
        Func<bool> hasPending = () => false;
        agent.Ports.HasPendingIterationInput = hasPending;

        var options = agent.ExposeBuildChatOptions();

        Assert.NotNull(options);
        Assert.Same(hasPending, options.HasPendingIterationInput);
        Assert.Null(options.OnIterationStart);
    }

    /// <summary>
    /// 会话身份不能因为"没有别的调参"被顺带丢掉 —— 托管工具任务靠它归属会话、完成时靠它叫醒会话。
    /// 丢掉的后果是静默的：任务记到空会话、GUI 面板按会话过滤看不到、完成也不回灌。
    /// </summary>
    [Fact]
    public async Task BuildChatOptions_WithOnlySessionId_KeepsSessionId() {
        var queryEngine = new Mock<IQueryEngine>();
        await using var agent = new ExposedAgent(queryEngine, new SubAgentOptions { SessionId = SessionId.From("session-only-1") });

        var options = agent.ExposeBuildChatOptions();

        Assert.NotNull(options);
        options.SessionId.Should().Be(SessionId.From("session-only-1"));
    }

    /// <summary>
    /// spawn 链路（ContextSetupMiddleware）只把会话写进 Context，SubAgentOptions.SessionId 恒为空 ——
    /// 只读 Options 会让子代理的托管任务全部落在空会话上：面板看不见、完成不回灌、收尾也不取消。
    /// </summary>
    [Fact]
    public async Task BuildChatOptions_WithoutOptionsSessionId_FallsBackToContextSessionId() {
        var queryEngine = new Mock<IQueryEngine>();
        await using var agent = new ExposedAgent(queryEngine);
        var agentContext = agent.Context;
        if (agentContext is null) {
            Assert.Fail("Context 未初始化");
            return;
        }
        agentContext.SessionId = SessionId.From("parent-session-7");

        var options = agent.ExposeBuildChatOptions();

        Assert.NotNull(options);
        options.SessionId.Should().Be(SessionId.From("parent-session-7"));
    }

    /// <summary>显式选项优先于上下文 —— spawn 链路可能给子代理分配自己的会话，不能被父会话覆盖</summary>
    [Fact]
    public async Task BuildChatOptions_ExplicitSessionId_WinsOverContext() {
        var queryEngine = new Mock<IQueryEngine>();
        await using var agent = new ExposedAgent(queryEngine, new SubAgentOptions { SessionId = SessionId.From("own-session") });
        var agentContext = agent.Context;
        if (agentContext is null) {
            Assert.Fail("Context 未初始化");
            return;
        }
        agentContext.SessionId = SessionId.From("parent-session-7");

        var options = agent.ExposeBuildChatOptions();

        Assert.NotNull(options);
        options.SessionId.Should().Be(SessionId.From("own-session"));
    }
}

