namespace Host.Tests.Engine;

/// <summary>
/// SlashCommandRunner NodeRegistry 路径测试 — DSG051 阶段4 移除旧路径后，
/// INodeRegistry + IProfileManager 成为唯一命令来源，不再有 ChatCommandRegistry 回退。
/// </summary>
public sealed class SlashCommandRunnerTests {
    /// <summary>探测命令 — 仅存在于 NodeRegistry 注入的 CommandCategoryNode 中。</summary>
    private sealed class ProbeCommand : IChatCommand {
        public int Executions { get; private set; }
        public string Name => "probe-di";
        public string Description => "DI 路径探测";
        public string Usage => "/probe-di";
        public string[] Aliases => [];
        public string ArgumentHint => string.Empty;
        public bool IsHidden => false;

        public Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
            Executions++;
            System.Console.WriteLine("probe executed");
            return Task.FromResult(ChatCommandResult.Continue());
        }
    }

    /// <summary>最小 DI 容器 — 命令执行必需服务。</summary>
    private static IServiceCollection MinimalServices() {
        var services = new ServiceCollection();
        services.AddSingleton<IChatService>(Mock.Of<IChatService>());
        services.AddSingleton<ICodeService>(Mock.Of<ICodeService>());
        services.AddSingleton<IPlanService>(Mock.Of<IPlanService>());
        services.AddSingleton<IToolRegistry>(Mock.Of<IToolRegistry>());
        services.AddSingleton<IFileSystem>(IO.FileSystem.FileSystemFactory.Create());
        return services;
    }

    /// <summary>构造 mock INodeRegistry — 返回包含探测命令的 CommandCategoryNode。</summary>
    private static INodeRegistry BuildNodeRegistryWithProbe(ProbeCommand probe) {
        var category = ChatCommandCategory.Other;
        var node = new CommandCategoryNode($"{category.ToValue()}-command", category, new[] { probe });
        var mock = new Mock<INodeRegistry>();
        mock.Setup(r => r.GetServicesForConsumerAsync<CommandCategoryNode>(
            "command-dispatch", It.IsAny<ResolvedProfile>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()))
            .ReturnsAsync(new[] { node });
        return mock.Object;
    }

    /// <summary>构造 mock IProfileManager — 返回 base Profile。</summary>
    private static IProfileManager BuildProfileManager() {
        var profiles = JoinCode.Composition.NodeRegistry.NodeProfileLoader.LoadFromResources();
        var resolver = new JoinCode.Composition.NodeRegistry.NodeProfileResolver(profiles);
        var resolved = resolver.Resolve("base");
        var mock = new Mock<IProfileManager>();
        mock.SetupGet(m => m.Current).Returns(resolved);
        mock.SetupGet(m => m.AvailableProfiles).Returns(profiles.Keys.Order().ToArray());
        return mock.Object;
    }

    /// <summary>NodeRegistry 包含探测命令 → 通过 NodeRegistry 路径执行。</summary>
    [Fact]
    public async Task RunAsync_ExecutesCommand_FromNodeRegistry() {
        var probe = new ProbeCommand();
        using var provider = MinimalServices()
            .AddSingleton(BuildNodeRegistryWithProbe(probe))
            .AddSingleton(BuildProfileManager())
            .BuildServiceProvider();

        var result = await SlashCommandRunner.RunAsync("/probe-di", provider);

        Assert.True(result.Handled);
        Assert.Equal(1, probe.Executions);
    }

    /// <summary>NodeRegistry 不包含探测命令 → 命令未被识别（Unknown）。</summary>
    [Fact]
    public async Task RunAsync_UnknownCommand_WhenNotInNodeRegistry() {
        var mockRegistry = new Mock<INodeRegistry>();
        mockRegistry.Setup(r => r.GetServicesForConsumerAsync<CommandCategoryNode>(
            "command-dispatch", It.IsAny<ResolvedProfile>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()))
            .ReturnsAsync(Array.Empty<CommandCategoryNode>());
        using var provider = MinimalServices()
            .AddSingleton(mockRegistry.Object)
            .AddSingleton(BuildProfileManager())
            .BuildServiceProvider();

        var result = await SlashCommandRunner.RunAsync("/probe-di", provider);

        Assert.False(result.Handled);
    }

    /// <summary>未知命令存在拼写近邻 → 提示附带最近命令建议（与 CLI 宿主同口径）。</summary>
    [Fact]
    public async Task RunAsync_UnknownCommandWithNearMiss_SuggestsClosest() {
        var probe = new ProbeCommand();
        using var provider = MinimalServices()
            .AddSingleton(BuildNodeRegistryWithProbe(probe))
            .AddSingleton(BuildProfileManager())
            .BuildServiceProvider();

        var result = await SlashCommandRunner.RunAsync("/probe-d", provider);

        Assert.False(result.Handled);
        Assert.Contains("是否想输入 /probe-di", result.Output);
    }

    /// <summary>
    /// TASK100 S10 / §25.7 D6 — command-dispatch 是实例型消费点：节点解析不到必须 fail-fast。
    /// <para>这里用<b>真实</b> NodeRegistry（不是 mock）：幽灵节点没有任何工厂。修复前
    /// registry 只记一条 Warning 就把它丢掉，Runner 拿到空清单 → 整类斜杠命令静默消失。</para>
    /// </summary>
    [Fact]
    public async Task RunAsync_Throws_WhenDeclaredCommandCategoryNodeCannotBeResolved() {
        var realRegistry = JoinCode.Composition.NodeRegistry.NodeRegistry.Build(new EmptyServiceProvider());
        var profile = new ResolvedProfile("ghost", new Dictionary<string, ResolvedConsumerConfig> {
            ["command-dispatch"] = new("command-dispatch", [
                new ResolvedNodeEntry("ghost-command", 100, null, FrozenDictionary<string, string>.Empty)
            ])
        }.ToFrozenDictionary(StringComparer.Ordinal));
        var profileManager = new Mock<IProfileManager>();
        profileManager.SetupGet(m => m.Current).Returns(profile);

        using var provider = MinimalServices()
            .AddSingleton<INodeRegistry>(realRegistry)
            .AddSingleton(profileManager.Object)
            .BuildServiceProvider();

        Func<Task> act = async () => await SlashCommandRunner.RunAsync("/help", provider);

        var assertion = await act.Should().ThrowAsync<InvalidOperationException>();
        assertion.Which.Message.Should().Contain("command-dispatch").And.Contain("ghost-command");
    }

    private sealed class EmptyServiceProvider : IServiceProvider {
        public object? GetService(Type serviceType) => null;
    }
}
