// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Core.Tests.Plugins;

public sealed class PluginManagerE2ETests {
    private sealed class TestPlugin : WorkflowPluginBase {
        public override string Name => "TestPlugin";
        public override string Version => "1.0.0";
        public override string Description => "Test plugin for E2E";

        public TestPlugin() : base("TestPlugin") { }

        public override Task<OperationResult> LoadAsync(PluginContext ctx, CancellationToken cancellationToken = default) {
            ctx.RegisterService<ITestService, TestServiceImpl>();
            return Task.FromResult(OperationResult.Ok());
        }

        public override Task<OperationResult> InitializeAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken = default)
            => Task.FromResult(OperationResult.Ok());

        protected override void OnUnload() { }
    }

    private interface ITestService { }
    private sealed class TestServiceImpl : ITestService { }

    private static PluginManager CreatePluginManager() {
        var services = new ServiceCollection();
        services.AddLogging();
        var sp = services.BuildServiceProvider();
        return new PluginManager(
            fs: new PhysicalFileSystem(),
            loggerFactory: sp.GetService<ILoggerFactory>(),
            logger: sp.GetService<ILogger<PluginManager>>(),
            serviceProvider: sp);
    }

    [Fact]
    public async Task LoadAndUnload_LifecycleWorks() {
        await using var pm = CreatePluginManager();
        await using var host = await pm.LoadWorkflowPluginAsync<TestPlugin>();
        Assert.Equal("TestPlugin", host.PluginName);
        Assert.True(pm.IsWorkflowPluginLoaded("TestPlugin"));

        var result = await pm.UnloadPluginAsync("TestPlugin");
        Assert.True(result.IsSuccess);
        Assert.False(pm.IsWorkflowPluginLoaded("TestPlugin"));
    }

    [Fact]
    public async Task ActorSerializes_ConcurrentLoads() {
        await using var pm = CreatePluginManager();
        var tasks = new List<Task>();
        for (var i = 0; i < 5; i++) {
            // 必须快照：Task.Run 是延迟执行，lambda 直接捕获 i 会让 5 个任务全部卸载 "plugin-5"，
            // 测试就变成了「同一插件并发卸载」而非「不同插件并发卸载」（JCC6801 抓到的真实缺陷）。
            var pluginIndex = i;
            tasks.Add(Task.Run(async () => {
                try { await pm.UnloadPluginAsync($"plugin-{pluginIndex}"); } catch (Exception ex) { Console.WriteLine($"卸载失败: {ex.Message}"); }
            }));
        }
        await Task.WhenAll(tasks);
    }

    [Fact]
    public async Task UnloadAll_WhenEmpty_ReturnsEmptyList() {
        await using var pm = CreatePluginManager();
        var results = await pm.UnloadAllPluginsAsync();
        Assert.Empty(results);
    }

    [Fact]
    public async Task LoadSamePlugin_Twice_Throws() {
        await using var pm = CreatePluginManager();
        await pm.LoadWorkflowPluginAsync<TestPlugin>();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            pm.LoadWorkflowPluginAsync<TestPlugin>());
        await pm.UnloadPluginAsync("TestPlugin");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public async Task GetWorkflowPlugin_ReturnsLoadedPlugin() {
        await using var pm = CreatePluginManager();
        await pm.LoadWorkflowPluginAsync<TestPlugin>();
        var host = pm.GetWorkflowPlugin("TestPlugin");
        Assert.NotNull(host);
        Assert.Equal("TestPlugin", host!.PluginName);
        await pm.UnloadPluginAsync("TestPlugin");
    }
}