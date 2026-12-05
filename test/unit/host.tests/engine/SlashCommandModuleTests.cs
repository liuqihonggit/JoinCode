namespace Host.Tests.Engine;

/// <summary>
/// SlashCommandModule 引擎模块测试（TASK065 F4）— GUI/TUI 引擎链的 ChatCommandRegistry 注册点：
/// 服务来自 <c>services/engine.yaml</c> 的工厂零件（<c>EngineParts.CreateChatCommandRegistry</c>，ADR 0183），
/// 模块本身只保留 <c>ISlashCommandRegistry</c> 场景转发；两个 HostedService 也由同一份生成注册声明。
/// CLI 链不经此模块（CliModule 宿主侧自有注册，两处注册形态一致互不干扰）。
/// </summary>
public sealed class SlashCommandModuleTests {
    /// <summary>模块上下文（Options/Config 最小面）。</summary>
    private static AppModuleContext Context() => new() {
        Options = new CommandLineOptions(),
        Config = new WorkflowConfig(),
    };

    /// <summary>注册描述符：ChatCommandRegistry 单例（清单工厂零件）+ ISlashCommandRegistry 场景转发。</summary>
    [Fact]
    public void ConfigureServices_RegistersCommandRegistrySingleton() {
        var services = new ServiceCollection();
        services.AddJoinCodeEngineAutoRegisteredServices();

        new SlashCommandModule().ConfigureServices(services, Context());

        Assert.Contains(services, d => d.ServiceType == typeof(ChatCommandRegistry)
            && d.Lifetime == Microsoft.Extensions.DependencyInjection.ServiceLifetime.Singleton);
        Assert.Contains(services, d => d.ServiceType == typeof(ISlashCommandRegistry));
    }

    /// <summary>构建解析：registry 单例含全量命令（生成器注册），ISlashCommandRegistry 转发解析同实例。</summary>
    [Fact]
    public void Build_ResolvesRegistryWithFullCommands() {
        var services = new ServiceCollection();
        services.AddJoinCodeEngineAutoRegisteredServices();
        new SlashCommandModule().ConfigureServices(services, Context());
        using var provider = services.BuildServiceProvider();

        var registry = provider.GetService<ChatCommandRegistry>();
        Assert.NotNull(registry);
        Assert.True(registry.HasCommand("help"));
        Assert.True(registry.HasCommand("exit"));
        Assert.Same(registry, provider.GetService<ISlashCommandRegistry>());
    }

    /// <summary>engine.yaml 的两条 HostedService 工厂条目应产出 IHostedService 描述符（原 HousekeepingModule 注册）。</summary>
    [Fact]
    public void EngineRegistration_RegistersHousekeepingHostedServices() {
        var services = new ServiceCollection();
        services.AddJoinCodeEngineAutoRegisteredServices();

        var hosted = services.Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)).ToList();
        Assert.Equal(2, hosted.Count);
        Assert.All(hosted, d => Assert.NotNull(d.ImplementationFactory));
    }
}
