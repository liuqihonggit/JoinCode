namespace Core.Tests.DependencyInjection;

/// <summary>
/// ServiceRegistration.AddInfrastructureServices 拆分后的 internal 子方法确定性测试。
/// <para>验证每个环境切换分支在对应环境变量下注册正确的服务实现，无时序依赖。</para>
/// <para>环境变量为进程级状态，测试通过 set/cleanup 保证确定性；ServiceProvider 用 await using 异步释放。</para>
/// </summary>
public sealed partial class ServiceRegistrationTest {
    /// <summary>
    /// 临时设置环境变量并在作用域结束时恢复原值。
    /// </summary>
    private sealed class EnvVarScope : IDisposable {
        private readonly string _varName;
        private readonly string? _originalValue;

        private EnvVarScope(string varName, string? newValue) {
            _varName = varName;
            _originalValue = Environment.GetEnvironmentVariable(varName);
            Environment.SetEnvironmentVariable(varName, newValue);
        }

        internal static EnvVarScope Set(JccEnvVar var, string? value) => new(var.ToValue(), value);

        public void Dispose() => Environment.SetEnvironmentVariable(_varName, _originalValue);
    }

    [Fact]
    public async Task RegisterHttpClientFactory_RegistersIHttpClientFactory() {
        var services = new ServiceCollection();
        CompositionServiceRegistration.RegisterHttpClientFactory(services);
        await using var sp = services.BuildServiceProvider();
        sp.GetService<IHttpClientFactory>().Should().NotBeNull("AddHttpClient 应注册 IHttpClientFactory");
    }

    [Fact]
    public void Select_Match_ReturnsMatchDescriptor() {
        using var scope = EnvVarScope.Set(JccEnvVar.ClockMode, "Fake");
        using var sp = new ServiceCollection().BuildServiceProvider();
        var descriptor = EnvSwitchRegistrar.Select<IClockService>(
            JccEnvVar.ClockMode, "Fake", nameof(IClockService),
            _ => new FakeClockService(), _ => new PhysicalClockService());
        descriptor.Should().NotBeNull("JCC_CLOCK_MODE=Fake 命中时应产生注册描述符");
        if (descriptor is null) return;
        descriptor.ServiceType.Should().Be<IClockService>();
        var factory = descriptor.ImplementationFactory;
        factory.Should().NotBeNull("描述符应携带工厂");
        if (factory is null) return;
        factory(sp).Should().BeOfType<FakeClockService>();
    }

    [Fact]
    public void Select_NoMatch_WithMiss_ReturnsMissDescriptor() {
        using var scope = EnvVarScope.Set(JccEnvVar.ClockMode, "Physical");
        using var sp = new ServiceCollection().BuildServiceProvider();
        var descriptor = EnvSwitchRegistrar.Select<IClockService>(
            JccEnvVar.ClockMode, "Fake", nameof(IClockService),
            _ => new FakeClockService(), _ => new PhysicalClockService());
        descriptor.Should().NotBeNull("未命中但有 whenMiss 时应注册默认实现");
        if (descriptor is null) return;
        var factory = descriptor.ImplementationFactory;
        factory.Should().NotBeNull("描述符应携带工厂");
        if (factory is null) return;
        factory(sp).Should().BeOfType<PhysicalClockService>();
    }

    [Fact]
    public async Task RegisterResilientHttpClientProviderSwitch_Enabled_RegistersResilientProvider() {
        using var scope = EnvVarScope.Set(JccEnvVar.ResilienceEnabled, "1");
        var services = new ServiceCollection();
        services.AddHttpClient();
        services.AddSingleton<DefaultHttpClientProvider>();
        services.AddEnvSwitch<IHttpClientProvider>(
            JccEnvVar.HttpMode, "Mock",
            _ => new MockHttpClientProvider(),
            sp => sp.GetRequiredService<DefaultHttpClientProvider>());
        CompositionServiceRegistration.RegisterResilientHttpClientProviderSwitch(services);
        await using var sp = services.BuildServiceProvider();
        var provider = sp.GetRequiredService<IResilientHttpClientProvider>();
        provider.Should().BeOfType<ResilientHttpClientProvider>("JCC_RESILIENCE_ENABLED=1 应注册 ResilientHttpClientProvider");
    }

    [Fact]
    public async Task RegisterResilientHttpClientProviderSwitch_Disabled_RegistersResilientProviderWithDisabledPolicy() {
        using var scope = EnvVarScope.Set(JccEnvVar.ResilienceEnabled, "0");
        var services = new ServiceCollection();
        services.AddSingleton<DefaultHttpClientProvider>();
        services.AddEnvSwitch<IHttpClientProvider>(
            JccEnvVar.HttpMode, "Mock",
            _ => new MockHttpClientProvider(),
            sp => sp.GetRequiredService<DefaultHttpClientProvider>());
        CompositionServiceRegistration.RegisterResilientHttpClientProviderSwitch(services);
        await using var sp = services.BuildServiceProvider();
        var provider = sp.GetRequiredService<IResilientHttpClientProvider>();
        provider.Should().BeOfType<ResilientHttpClientProvider>("禁用韧性仍应注册 ResilientHttpClientProvider（带 disabled 策略）");
    }

    [Fact]
    public void Select_NoMatch_WithoutMiss_ReturnsNull() {
        using var scope = EnvVarScope.Set(JccEnvVar.NotificationMode, "Windows");
        var descriptor = EnvSwitchRegistrar.Select<INotificationService>(
            JccEnvVar.NotificationMode, "Console", nameof(INotificationService),
            _ => new ConsoleNotificationService(), null);
        descriptor.Should().BeNull("未命中且没有 whenMiss 时应「不注册」，由清单默认 type 条目兜底");
    }

    [Fact]
    public async Task RegisterBrowserAutomationSwitch_DefaultMode_RegistersNoOp() {
        using var scope = EnvVarScope.Set(JccEnvVar.BrowserAutomation, "None");
        var services = new ServiceCollection();
        CompositionServiceRegistration.RegisterBrowserAutomationSwitch(services);
        await using var sp = services.BuildServiceProvider();
        var browser = sp.GetRequiredService<IBrowserAutomationService>();
        browser.Should().BeOfType<NoOpBrowserAutomationService>("默认模式应注册 NoOpBrowserAutomationService");
    }

    [Fact]
    public async Task RegisterBrowserAutomationSwitch_PuppeteerMode_DoesNotRegisterNoOp() {
        using var scope = EnvVarScope.Set(JccEnvVar.BrowserAutomation, "Puppeteer");
        var services = new ServiceCollection();
        CompositionServiceRegistration.RegisterBrowserAutomationSwitch(services);
        await using var sp = services.BuildServiceProvider();
        sp.GetService<IBrowserAutomationService>().Should().BeNull("Puppeteer 模式不应注册 NoOp（由其他注册器负责）");
    }

    [Fact]
    public async Task RegisterProcessEncodingServices_RegistersBothInterfaces() {
        var services = new ServiceCollection();
        CompositionServiceRegistration.RegisterProcessEncodingServices(services);
        await using var sp = services.BuildServiceProvider();
        sp.GetService<IProcessEncodingProvider>().Should().NotBeNull("应注册 IProcessEncodingProvider");
        sp.GetService<IProcessStartInfoBuilder>().Should().NotBeNull("应注册 IProcessStartInfoBuilder");
    }

    [Fact]
    public async Task AddInfrastructureServices_OrchestratesRemainingSubMethods() {
        using var resilienceScope = EnvVarScope.Set(JccEnvVar.ResilienceEnabled, "0");
        using var browserScope = EnvVarScope.Set(JccEnvVar.BrowserAutomation, "None");

        var services = new ServiceCollection();
        // IHttpClientProvider 的运行期切换已迁到 services/*.yaml（ADR 0184），这里补一个最小实现供韧性层使用。
        services.AddSingleton<IHttpClientProvider>(new MockHttpClientProvider());
        CompositionServiceRegistration.AddInfrastructureServices(services);

        await using var sp = services.BuildServiceProvider();
        sp.GetService<IHttpClientFactory>().Should().NotBeNull();
        sp.GetService<IResilientHttpClientProvider>().Should().NotBeNull();
        sp.GetService<IBrowserAutomationService>().Should().BeOfType<NoOpBrowserAutomationService>();
        sp.GetService<IProcessEncodingProvider>().Should().NotBeNull();
        sp.GetService<IProcessStartInfoBuilder>().Should().NotBeNull();
    }

    [Fact]
    public async Task ManifestEnvSwitch_NotificationConsole_OverridesDefaultImplementation() {
        using var scope = EnvVarScope.Set(JccEnvVar.NotificationMode, "Console");
        await using var sp = BuildCompositionProviderFromManifest();
        sp.GetRequiredService<INotificationService>().Should().BeOfType<ConsoleNotificationService>(
            "services/misc_services.yaml 的 envSwitch 应覆盖同 id 的 type 条目（ADR 0184）");
    }

    [Fact]
    public async Task ManifestEnvSwitch_NotificationDefault_KeepsManifestType() {
        using var scope = EnvVarScope.Set(JccEnvVar.NotificationMode, "Windows");
        await using var sp = BuildCompositionProviderFromManifest();
        sp.GetRequiredService<INotificationService>().Should().BeOfType<NotificationService>(
            "未命中且无 whenMiss 时应保留清单 type 条目的默认实现");
    }

    [Fact]
    public async Task ManifestEnvSwitch_TaskMemory_OverridesDefaultImplementation() {
        using var scope = EnvVarScope.Set(JccEnvVar.TaskServiceMode, "Memory");
        await using var sp = BuildCompositionProviderFromManifest();
        sp.GetRequiredService<ITaskService>().Should().BeOfType<TaskService>(
            "services/scheduling.yaml 的 envSwitch 应转发到内存 TaskService（ADR 0184）");
    }

    /// <summary>
    /// 直接走生成器产出的真实装配入口，验证 YAML 声明与运行期注册的一致性。
    /// </summary>
    private static ServiceProvider BuildCompositionProviderFromManifest() {
        var services = new ServiceCollection();
        services.AddJoinCodeCompositionAutoRegisteredServices();
        return services.BuildServiceProvider();
    }
}
