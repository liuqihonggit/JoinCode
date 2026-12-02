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
            : base("task", options, queryEngine.Object, null) { }
        public QueryOptions? ExposeBuildChatOptions() => BuildChatOptions();
    }

    [Fact]
    public async Task BuildChatOptions_WithRetryNotifier_CarriesOnRetryCallback() {
        var queryEngine = new Mock<IQueryEngine>();
        await using var agent = new ExposedAgent(queryEngine);
        Action<QueryRetryNotification> notifier = _ => { };
        agent.RetryNotifier = notifier;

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
        agent.IterationStartInjector = injector;
        agent.HasPendingIterationInput = hasPending;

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
        agent.HasPendingIterationInput = hasPending;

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
        await using var agent = new ExposedAgent(queryEngine, new SubAgentOptions { SessionId = "session-only-1" });

        var options = agent.ExposeBuildChatOptions();

        Assert.NotNull(options);
        Assert.Equal("session-only-1", options.SessionId);
    }
}

