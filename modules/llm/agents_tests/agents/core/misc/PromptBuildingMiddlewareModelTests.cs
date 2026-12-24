namespace Core.Agents.Tests.Unit.Agents;

/// <summary>
/// PromptBuildingMiddleware（DSG069）：把与 ContextSetupMiddleware 一致的生效模型传给提示词构建器。
/// </summary>
public sealed class PromptBuildingMiddlewareModelTests {
    private static MiddlewareDelegate<UnifiedSpawnContext> NoopNext => (_, _) => Task.CompletedTask;

    [Fact]
    public async Task Invoke_ExplicitModel_PassedToPromptBuilder() {
        var builder = new CapturingPromptBuilder();
        await using var mw = new PromptBuildingMiddleware(builder);
        var ctx = CreateContext(new AgentSpawnOptions {
            Description = "修复登录",
            Prompt = "执行",
            Role = AgentRole.Executor,
            Variant = ExecutorVariant.Code,
            Model = "claude-sonnet-4-5",
        });

        await mw.InvokeAsync(ctx, NoopNext, default);

        Assert.Equal("code", builder.LastAgentType);
        Assert.Equal("claude-sonnet-4-5", builder.LastModel);
        Assert.Equal("PROMPT:修复登录", ctx.SystemPrompt);
    }

    [Fact]
    public async Task Invoke_InheritedModel_UsesParentCacheSafeModelId() {
        var builder = new CapturingPromptBuilder();
        var accessor = new Mock<ISubAgentContextAccessor>();
        accessor.SetupGet(x => x.Current).Returns(new SubAgentContext {
            AgentId = AgentId.From("parent"),
            Role = AgentRole.Coordinator,
            Task = "main",
            CacheSafeParams = new CacheSafeParams { ModelId = "claude-opus-4-6" },
        });
        await using var mw = new PromptBuildingMiddleware(builder, subAgentContextAccessor: accessor.Object);
        var ctx = CreateContext(new AgentSpawnOptions {
            Description = "探索",
            Prompt = "执行",
            Role = AgentRole.Executor,
            Variant = ExecutorVariant.Explore,
        });

        await mw.InvokeAsync(ctx, NoopNext, default);

        Assert.Equal("explore", builder.LastAgentType);
        Assert.Equal("claude-opus-4-6", builder.LastModel);
    }

    private static UnifiedSpawnContext CreateContext(AgentSpawnOptions options) => new() {
        Task = options.Description,
        SpawnOptions = options,
    };

    private sealed class CapturingPromptBuilder : IAgentPromptBuilder {
        public string? LastAgentType { get; private set; }
        public string? LastModel { get; private set; }

        public Task<string> BuildSystemPromptAsync(
            string? agentType, string task, IReadOnlyList<string>? context = null,
            CancellationToken cancellationToken = default, string? model = null) {
            LastAgentType = agentType;
            LastModel = model;
            return Task.FromResult($"PROMPT:{task}");
        }

        public Task<string> BuildSystemPromptAsync(
            string? agentType, string task, IReadOnlyList<string>? context,
            AgentPromptContext? promptContext, CancellationToken cancellationToken = default, string? model = null) =>
            BuildSystemPromptAsync(agentType, task, context, cancellationToken, model);
    }
}