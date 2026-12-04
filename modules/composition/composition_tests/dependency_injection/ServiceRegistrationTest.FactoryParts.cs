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
}
