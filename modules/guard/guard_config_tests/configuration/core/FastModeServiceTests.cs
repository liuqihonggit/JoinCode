#pragma warning disable JCC3010, JCC3011, JCC3012
// JCC9203 抑制: 存量释放超时, 后续异步化改造
#pragma warning disable JCC9203
namespace Core.Configuration.Tests;

public sealed class FastModeServiceTests : IDisposable {
    private static readonly IModelConfigLoader Loader = new ModelConfigLoader();
    private static readonly string DefaultModelId = Loader.GetDefaultModelId("openai");
    private static readonly string DefaultFastModelId = Loader.GetDefaultFastModelId("openai");

    private readonly FastModeService _service;
    private EventHandler<FastModeChangedEventArgs>? _onFastModeChanged;
    private bool _disposed;

    public FastModeServiceTests() {
        _service = new FastModeService(
            config: null,
            fastModelId: DefaultFastModelId,
            cooldownDuration: TimeSpan.FromMilliseconds(200));
    }

    /// <summary>屏障 — QuerySync 发查询命令,FIFO 确保之前所有 Tell 命令都处理完</summary>
    private void Drain() => _ = _service.IsFastModeActive;

    [Fact]
    public void Initial_State_Should_Not_Be_Active() {
        Assert.False(_service.IsFastModeActive);
    }

    [Fact]
    public void Initial_PrimaryModel_Should_Be_Set() {
        Assert.Equal(DefaultModelId, _service.PrimaryModelId);
    }

    [Fact]
    public void Initial_FastModel_Should_Be_Set() {
        Assert.Equal(DefaultFastModelId, _service.FastModelId);
    }

    [Fact]
    public void Activate_Should_Set_IsActive() {
        _service.Activate();

        Assert.True(_service.IsFastModeActive);
    }

    [Fact]
    public void Activate_Should_Raise_Event() {
        FastModeChangedEventArgs? eventArgs = null;
        _onFastModeChanged = (_, e) => eventArgs = e;
        _service.FastModeChanged += _onFastModeChanged;

        _service.Activate();
        Drain();

        Assert.NotNull(eventArgs);
        Assert.True(eventArgs.IsFastModeActive);
        Assert.Equal(DefaultFastModelId, eventArgs.ActiveModelId);
        Assert.Equal(DefaultModelId, eventArgs.InactiveModelId);
    }

    [Fact]
    public void Deactivate_Should_Clear_IsActive() {
        _service.Activate();
        _service.Deactivate();

        Assert.False(_service.IsFastModeActive);
    }

    [Fact]
    public void Deactivate_Should_Raise_Event() {
        _service.Activate();
        FastModeChangedEventArgs? eventArgs = null;
        _onFastModeChanged = (_, e) => eventArgs = e;
        _service.FastModeChanged += _onFastModeChanged;

        _service.Deactivate();
        Drain();

        Assert.NotNull(eventArgs);
        Assert.False(eventArgs.IsFastModeActive);
        Assert.Equal(DefaultModelId, eventArgs.ActiveModelId);
        Assert.Equal(DefaultFastModelId, eventArgs.InactiveModelId);
    }

    [Fact]
    public void Toggle_Should_Switch_State() {
        Assert.False(_service.IsFastModeActive);

        _service.Toggle();
        Assert.True(_service.IsFastModeActive);

        _service.Toggle();
        Assert.False(_service.IsFastModeActive);
    }

    [Fact]
    public void SetFastModel_Should_Update_FastModelId() {
        _service.SetFastModel("gpt-4.1-nano");

        Assert.Equal("gpt-4.1-nano", _service.FastModelId);
    }

    [Fact]
    public void SetPrimaryModel_Should_Update_PrimaryModelId() {
        _service.SetPrimaryModel("gpt-4.1");

        Assert.Equal("gpt-4.1", _service.PrimaryModelId);
    }

    [Fact]
    public void SetFastModel_Should_Reject_Empty() {
        Assert.Throws<ArgumentException>(() => _service.SetFastModel(""));
    }

    [Fact]
    public void SetPrimaryModel_Should_Reject_Empty() {
        Assert.Throws<ArgumentException>(() => _service.SetPrimaryModel(""));
    }

    [Fact]
    public void GetCurrentModelId_Should_Return_Primary_When_Inactive() {
        Assert.Equal(DefaultModelId, _service.GetCurrentModelId());
    }

    [Fact]
    public void GetCurrentModelId_Should_Return_Fast_When_Active() {
        _service.Activate();

        Assert.Equal(DefaultFastModelId, _service.GetCurrentModelId());
    }

    [Fact]
    public async Task Cooldown_Should_Auto_Deactivate() {
        using var deactivatedSignal = new SemaphoreSlim(0, 1);
        _onFastModeChanged = (_, e) => {
            if (!e.IsFastModeActive) deactivatedSignal.Release();
        };
        _service.FastModeChanged += _onFastModeChanged;

        _service.Activate();
        Assert.True(_service.IsFastModeActive);

        // 等待 cooldown 定时器触发 Deactivate 事件，替代轮询
        await deactivatedSignal.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

        Assert.False(_service.IsFastModeActive);
    }

    [Fact]
    public void Activate_Idempotent_Should_Not_Raise_Duplicate_Events() {
        var eventCount = 0;
        _onFastModeChanged = (_, _) => eventCount++;
        _service.FastModeChanged += _onFastModeChanged;

        _service.Activate();
        _service.Activate();
        Drain();

        Assert.Equal(1, eventCount);
    }

    [Fact]
    public void Deactivate_When_Not_Active_Should_Not_Raise_Event() {
        var eventCount = 0;
        _onFastModeChanged = (_, _) => eventCount++;
        _service.FastModeChanged += _onFastModeChanged;

        _service.Deactivate();
        Drain();

        Assert.Equal(0, eventCount);
    }

    // ── 运行时换模型的唯一生效通道 ────────────────────────────────────────────
    // 请求层四个 QueryService 每轮都读 Config.ModelId（OpenAIQueryService.cs:274 /
    // AnthropicQueryService.cs:70 / ResponsesQueryService.cs:292 / JevQueryService.cs:108），
    // 而 Config 就是装配期传进内核的 WorkflowConfig.Provider 同一实例
    // （ServiceRegistration.Kernel.cs:15）。所以「切了模型下一轮还发旧模型」的唯一原因，
    // 是 SetPrimaryModel 只改了 Actor 私有字段、没写回这个实例。下面三条锁死这条通道。

    [Fact]
    public async Task SetPrimaryModel_Should_Write_Through_To_ProviderConfig() {
        var config = new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = "openai", ModelId = "old-model" },
        };
        await using var service = new FastModeService(config, fastModelId: "fast-model");

        service.SetPrimaryModel("new-model");

        // 同步可见：调用一返回就写回，不等 Actor 邮箱 —— 否则「已切模型」的应答与
        // 真实请求所用模型之间存在一个窗口，SDK 侧 set_model 回什么值都不算数。
        Assert.Equal("new-model", config.Provider.ModelId);
    }

    [Fact]
    public async Task SetPrimaryModel_Should_Mutate_The_Same_ProviderConfig_Instance() {
        // 消费者持的是引用而非拷贝：必须原地改，换新对象（record with）对它不可见。
        // /vendor 之所以切了供应商不生效，正是因为它用 `config with { Provider = ... }` 造了新对象。
        var config = new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = "openai", ModelId = "old-model" },
        };
        var providerHeldByQueryService = config.Provider;
        await using var service = new FastModeService(config, fastModelId: "fast-model");

        service.SetPrimaryModel("new-model");

        Assert.Equal("new-model", providerHeldByQueryService.ModelId);
        Assert.Same(config.Provider, providerHeldByQueryService);
    }

    [Fact]
    public async Task SetPrimaryModel_Without_Config_Should_Only_Update_Actor_State() {
        // 精简启动与单测形态没有 WorkflowConfig：不得抛，只更新内存状态（既有行为）。
        await using var service = new FastModeService(config: null, fastModelId: "fast-model");

        service.SetPrimaryModel("gpt-4.1");

        Assert.Equal("gpt-4.1", service.PrimaryModelId);
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        if (_onFastModeChanged is not null) _service.FastModeChanged -= _onFastModeChanged;
        _service.DisposeAsync().AsTask().Wait();
    }
}
#pragma warning restore JCC3010, JCC3011, JCC3012