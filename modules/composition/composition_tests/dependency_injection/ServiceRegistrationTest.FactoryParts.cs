namespace Core.Tests.DependencyInjection;

public sealed partial class ServiceRegistrationTest {
    /// <summary>
    /// ADR 0183：清单 <c>factory:</c> 条目的参数由 DI 解析。
    /// <para>
    /// 解析这 6 个派生配置即证明生成器产出的 <c>sp.GetRequiredService&lt;T&gt;()</c> 接线正确 ——
    /// 只检查描述符存在无法覆盖工厂表达式本身。
    /// </para>
    /// </summary>
    [Fact]
    public void FactoryParts_ResolveDerivedConfigFromDi() {
        var services = CreateServices();
        services.AddSingleton(new WorkflowConfig());
        services.Configure<FileOperationConfig>(_ => { });
        services.Configure<ShellExecutionConfig>(_ => { });
        CompositionServiceRegistration.AddJoinCodeCompositionAutoRegisteredServices(services);

        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<ToolScoreConfig>().Should().NotBeNull();
        provider.GetRequiredService<HashSet<string>>().Should().NotBeNull();
        provider.GetRequiredService<Dictionary<string, int>>().Should().NotBeNull();
        provider.GetRequiredService<List<HyperedgeSettings>>().Should().NotBeNull();
        provider.GetRequiredService<FileOperationConfig>().Should().NotBeNull();
        provider.GetRequiredService<ShellExecutionConfig>().Should().NotBeNull();
    }

    /// <summary>
    /// ADR 0183 批次⑧：装配层 lambda 迁入工厂零件后，可独立解析的服务仍能解析；
    /// 依赖重的服务（节点注册表 / 上下文折叠）只断言描述符存在，解析覆盖留在真机验收。
    /// </summary>
    [Fact]
    public async Task FactoryParts_ResolveAssemblyLevelServices() {
        var services = CreateServices();
        CompositionServiceRegistration.AddJoinCodeCompositionAutoRegisteredServices(services);

        // ReadOnlyCommandDetector 只实现 IAsyncDisposable，容器必须异步释放。
        await using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IOptions<QueryEngineConfig>>().Should().NotBeNull();
        provider.GetRequiredService<ReadOnlyCommandProbe>().Should().NotBeNull();
        provider.GetRequiredService<Api.LLM.QueryServices.Nodes.LlmProviderDeclaration>().Should().NotBeNull();
        provider.GetRequiredService<AgentRoleDeclaration>().Should().NotBeNull();
        provider.GetRequiredService<IChatPreprocessor>().Should().NotBeNull();

        services.Should().Contain(d => d.ServiceType.Name == "NodeProfileResolver");
        services.Should().Contain(d => d.ServiceType.Name == "INodeRegistry");
        services.Should().Contain(d => d.ServiceType.Name == "ChatContextOptions");
    }
}
