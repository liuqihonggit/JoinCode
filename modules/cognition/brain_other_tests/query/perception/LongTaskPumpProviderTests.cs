namespace Core.Tests.Query.Perception;

/// <summary>长任务目标复核泵 provider — 默认仅主代理接收，子开关关闭回退为子代理也接收。</summary>
public sealed class LongTaskPumpProviderTests {
    private static PerceptionRuntimeRequest CreateRequest() => new() {
        QueryContext = new QueryMiddlewareContext {
            UserInput = "test",
            ChatHistory = new MessageList(),
            Config = new QueryEngineConfig(),
            Kernel = new Mock<IChatClient>().Object,
            ToolRegistry = new Mock<IToolRegistry>().Object,
        },
        ServiceProvider = new FixedServiceProvider(),
        ResolveSessionId = static _ => null,
        StartBackgroundInstalls = static (_, _, _, _) => [],
        CreateWatchdogRecovery = static _ => null,
    };

    [Fact]
    public async Task CreateAsync_SubAgent_DefaultMainOnly_SkipsSource() {
        using var scope = new SubAgentContext {
            AgentId = AgentId.From("sub-code"),
            Role = AgentRole.Executor,
            ParentAgentId = AgentId.From("main"),
            Task = "bounded coding task",
        }.EnterScope();

        var sources = await LongTaskPumpProvider.CreateAsync(CreateRequest(), CancellationToken.None);

        sources.Should().BeEmpty("子代理任务由父代理约束，默认不接收小时泵");
    }

    [Fact]
    public async Task CreateAsync_MainAgent_ReturnsSource() {
        var sources = await LongTaskPumpProvider.CreateAsync(CreateRequest(), CancellationToken.None);

        sources.Should().ContainSingle().Which.Should().BeOfType<LongTaskPumpSource>();
    }

    [Fact]
    public async Task CreateAsync_SubAgent_MainOnlySwitchOff_RestoresSource() {
        // 分段拼接避免测试源码硬编码完整环境变量名干扰词典扫描（同 SituationPerceptionSourceTests）。
        var mainOnlyEnv = string.Join("_", "JCC", "LONG", "TASK", "PUMP", "MAIN", "ONLY");
        var previous = Environment.GetEnvironmentVariable(mainOnlyEnv);
        try {
            Environment.SetEnvironmentVariable(mainOnlyEnv, "0");
            using var scope = new SubAgentContext {
                AgentId = AgentId.From("sub-code"),
                Role = AgentRole.Executor,
                ParentAgentId = AgentId.From("main"),
                Task = "bounded coding task",
            }.EnterScope();

            var sources = await LongTaskPumpProvider.CreateAsync(CreateRequest(), CancellationToken.None);

            sources.Should().ContainSingle("子开关关闭时回退为子代理也接收小时泵（用于消融/回退）");
        } finally {
            Environment.SetEnvironmentVariable(mainOnlyEnv, previous);
        }
    }

    private sealed class FixedServiceProvider : IServiceProvider {
        public object? GetService(Type serviceType) => null;
    }
}
