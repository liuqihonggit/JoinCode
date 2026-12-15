namespace Guard.Tests.Configuration;

/// <summary>
/// TASK151 / ADR 0170 — 供应商切换服务：一次把六项写齐，两个入口共用。
/// <para>锁住的不是「字段被改了」，而是「改完之后下一轮请求真的会去新供应商」：
/// Protocol / Endpoint / Definition 三项此前是 init-only，切换只改 Vendor + ModelId，
/// 于是请求带着新供应商的模型名打到旧端点（TASK150 §6.1 的现象）。</para>
/// </summary>
public class ProviderSwitchServiceTests {
    private const string OpenAiEndpoint = "https://api.openai.com/v1";

    [Fact]
    public async Task SwitchTo_KnownVendor_Should_FollowProtocolEndpointAndDefinition() {
        var config = Config();
        await using var service = Service(config);

        var result = service.SwitchTo("anthropic");

        result.Applied.Should().BeTrue();
        result.Error.Should().BeNull();
        config.Provider.Vendor.Should().Be("anthropic");
        config.Provider.Protocol.Should().Be("anthropic", "协议决定用哪个 QueryService 实现");
        config.Provider.Definition?.ProviderName.Should().Be("anthropic", "定义必须换成目标供应商的");
        config.Provider.Endpoint.Should().NotBe(OpenAiEndpoint, "端点必须跟着供应商换，否则新模型名打到旧端点");
    }

    [Fact]
    public async Task SwitchTo_KnownVendor_Should_FollowDefaultModel() {
        var config = Config();
        await using var service = Service(config);

        var result = service.SwitchTo("anthropic");

        result.ModelId.Should().NotBeNullOrWhiteSpace();
        config.Provider.ModelId.Should().Be(result.ModelId);
    }

    [Fact]
    public async Task SwitchTo_UnknownVendor_Should_RejectWithoutTouchingConfig() {
        var config = Config();
        await using var service = Service(config);

        var result = service.SwitchTo("no-such-vendor");

        result.Applied.Should().BeFalse();
        result.Error.Should().Contain("no-such-vendor");
        config.Provider.Vendor.Should().Be("openai", "拒绝不能半生效");
        config.Provider.Protocol.Should().Be("openai-compatible");
    }

    [Fact]
    public async Task SwitchTo_WithoutWorkflowConfig_Should_Reject() {
        await using var service = new ProviderSwitchService(config: null, registry: Registry());

        var result = service.SwitchTo("anthropic");

        result.Applied.Should().BeFalse();
        result.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task SwitchTo_WhenEndpointPinnedByEnv_Should_KeepIt() {
        var config = Config();
        await using var service = Service(config);
        var previous = Environment.GetEnvironmentVariable(JccEnvVar.Endpoint.ToValue());

        try {
            Environment.SetEnvironmentVariable(JccEnvVar.Endpoint.ToValue(), "http://localhost:18086/v1");

            service.SwitchTo("anthropic");

            config.Provider.Endpoint.Should().Be("http://localhost:18086/v1",
                "JCC_ENDPOINT 是显式覆盖（本地 mock / 企业网关），切换不该把它改回官方地址");
        } finally {
            Environment.SetEnvironmentVariable(JccEnvVar.Endpoint.ToValue(), previous);
        }
    }

    [Fact]
    public async Task SwitchTo_WhenEndpointPinnedByEnv_Should_StillSwitchProtocol() {
        var config = Config();
        await using var service = Service(config);
        var previous = Environment.GetEnvironmentVariable(JccEnvVar.Endpoint.ToValue());

        try {
            Environment.SetEnvironmentVariable(JccEnvVar.Endpoint.ToValue(), "http://localhost:18086/v1");

            service.SwitchTo("anthropic");

            config.Provider.Protocol.Should().Be("anthropic", "端点被钉住不代表协议也不切");
        } finally {
            Environment.SetEnvironmentVariable(JccEnvVar.Endpoint.ToValue(), previous);
        }
    }

    [Fact]
    public async Task SwitchTo_WhenTargetVendorHasConfiguredEndpoint_Should_UseConfiguredEndpoint() {
        var config = Config();
        await using var service = Service(config, new StubEndpointSource(("anthropic", "https://llm-gw.corp/anthropic")));

        var result = service.SwitchTo("anthropic");

        result.Applied.Should().BeTrue();
        config.Provider.Endpoint.Should().Be("https://llm-gw.corp/anthropic",
            "用户在 settings.json 里配的端点是用户意图（企业网关/区域代理），切换必须跟随；否则请求退回官方地址，人却看到「已切换」");
        result.Notes.Should().Contain(note => note.Contains("vendor.anthropic.endpoint"),
            "端点从哪来必须可归因 —— 与供应商/协议同一个口径");
    }

    [Fact]
    public async Task SwitchTo_WhenTargetVendorNotConfigured_Should_FallBackToDefinitionDefault() {
        var config = Config();
        await using var service = Service(config, new StubEndpointSource(("openai", OpenAiEndpoint)));

        var result = service.SwitchTo("no-fast");

        result.Applied.Should().BeTrue();
        config.Provider.Endpoint.Should().Be("https://no-fast.example/v1",
            "配置里没给端点时才用定义默认值 —— 定义只是兜底，不是第一来源");
    }

    [Fact]
    public async Task SwitchTo_WhenNeitherConfiguredNorDefinitionEndpoint_Should_LeaveEmpty() {
        var config = Config();
        await using var service = Service(config, new StubEndpointSource());

        service.SwitchTo("anthropic");

        config.Provider.Endpoint.Should().BeNull("两边都没有端点时交给协议内置地址；保留旧供应商端点才是错的");
    }

    [Fact]
    public async Task SwitchTo_WhenEndpointPinnedByEnv_Should_IgnoreConfiguredEndpoint() {
        var config = Config();
        await using var service = Service(config, new StubEndpointSource(("anthropic", "https://llm-gw.corp/anthropic")));
        var previous = Environment.GetEnvironmentVariable(JccEnvVar.Endpoint.ToValue());

        try {
            Environment.SetEnvironmentVariable(JccEnvVar.Endpoint.ToValue(), "http://localhost:18086/v1");

            var result = service.SwitchTo("anthropic");

            config.Provider.Endpoint.Should().Be("http://localhost:18086/v1",
                "JCC_ENDPOINT 是企业网关/探针的显式覆盖，优先级高于 settings.json，切换不覆盖");
            result.Notes.Should().Contain(note => note.Contains(JccEnvVar.Endpoint.ToValue()));
        } finally {
            Environment.SetEnvironmentVariable(JccEnvVar.Endpoint.ToValue(), previous);
        }
    }

    [Fact]
    public async Task SwitchTo_WithoutEndpointSource_Should_KeepDefinitionDefault() {
        var config = Config();
        await using var service = new ProviderSwitchService(config, Registry());

        service.SwitchTo("no-fast");

        config.Provider.Endpoint.Should().Be("https://no-fast.example/v1", "没有端点通道（精简装配）时行为不变");
    }

    [Fact]
    public async Task SwitchTo_WhenTargetApiKeyMissing_Should_NoteItInsteadOfReusingOldKey() {
        var config = Config();
        await using var service = Service(config);
        var previous = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");

        try {
            Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", null);

            var result = service.SwitchTo("anthropic");

            config.Provider.ApiKey.Should().BeEmpty("把 OpenAI 的密钥发给 Anthropic 只会得到看不懂的 401");
            result.Notes.Should().Contain(note => note.Contains("API Key"));
            result.Notes.Should().Contain(note => note.Contains("已切换"), "切换已经发生，下一步是配置后重试或切回");
            result.Notes.Should().NotContain(note => note.Contains("请先配置再切换"), "写回发生在提示之前，顺序不能写反");
        } finally {
            Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", previous);
        }
    }

    [Fact]
    public async Task SwitchTo_WhenTargetApiKeyInEnv_Should_UseIt() {
        var config = Config();
        await using var service = Service(config);
        var previous = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");

        try {
            Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "sk-ant-runtime");

            service.SwitchTo("anthropic");

            config.Provider.ApiKey.Should().Be("sk-ant-runtime");
        } finally {
            Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", previous);
        }
    }

    [Fact]
    public async Task SwitchTo_WhenFastModeUnsupported_Should_TurnItOff() {
        var config = Config();
        config.FastMode = true;
        var fastMode = new RecordingFastModeService { IsFastModeActive = true };
        await using var service = new ProviderSwitchService(config, Registry(), fastMode);

        var result = service.SwitchTo("no-fast");

        result.Applied.Should().BeTrue();
        fastMode.DeactivateCalls.Should().Be(1);
        config.FastMode.Should().BeFalse("请求侧只读 config.FastMode，界面台账关了不算关");
        result.Notes.Should().Contain(note => note.Contains("快速模式"));
    }

    [Fact]
    public async Task SwitchTo_Should_KeepFastModeLedgerInSyncWithPrimaryModel() {
        var config = Config();
        var fastMode = new RecordingFastModeService();
        await using var service = new ProviderSwitchService(config, Registry(), fastMode);

        service.SwitchTo("anthropic");

        fastMode.PrimaryModelId.Should().Be(config.Provider.ModelId,
            "两个入口都靠 SetPrimaryModel 同步 Actor 台账，漏了会出现「显示 A、请求用 B」");
    }

    /// <summary>
    /// 协议未在 profile 声明 → 切换期就拒绝。
    /// <para>请求期（LLM 层的 LlmProviderDeclaration）也会拒，但那时配置已经写完了，
    /// 用户看到「已切换」再看到下一轮报错，会以为是自己操作错了。</para>
    /// </summary>
    [Fact]
    public async Task SwitchTo_ProtocolNotDeclaredInProfile_Should_RejectBeforeTouchingConfig() {
        var config = Config();
        var gate = new StubProtocolEnablement(disabled: [ProtocolKind.Anthropic]);
        await using var service = new ProviderSwitchService(config, Registry(), protocolEnablement: gate);

        var result = service.SwitchTo("anthropic");

        result.Applied.Should().BeFalse();
        result.Error.Should().Contain("anthropic").And.Contain("声明", "要告诉用户去哪里补声明");
        config.Provider.Vendor.Should().Be("openai", "拒绝不能半生效");
        config.Provider.Protocol.Should().Be("openai-compatible");
        config.Provider.ModelId.Should().Be("gpt-4o");
        config.Provider.Definition?.ProviderName.Should().Be("openai");
    }

    [Fact]
    public async Task SwitchTo_ProtocolDeclared_Should_Apply() {
        var config = Config();
        await using var service = new ProviderSwitchService(config, Registry(), protocolEnablement: new StubProtocolEnablement());

        var result = service.SwitchTo("anthropic");

        result.Applied.Should().BeTrue();
        config.Provider.Protocol.Should().Be("anthropic");
    }

    /// <summary>新模型不支持 max effort → 降为 high（与 set_model 的降级同口径，只降一档）。</summary>
    [Fact]
    public async Task SwitchTo_WhenNewModelLacksMaxEffort_Should_DowngradeToHigh() {
        var config = Config();
        var effort = new RecordingEffortLevelSetting { Current = EffortLevel.Max };
        await using var service = new ProviderSwitchService(config, Registry(), effortLevel: effort);

        var result = service.SwitchTo("no-max");

        result.Applied.Should().BeTrue();
        effort.Current.Should().Be(EffortLevel.High, "max 在发请求时是硬编码的大预算，不支持的模型会直接报错");
        effort.SetCalls.Should().Be(1);
        result.Notes.Should().Contain(note => note.Contains("max effort"));
    }

    [Fact]
    public async Task SwitchTo_WhenNewModelSupportsMaxEffort_Should_KeepMax() {
        var config = Config();
        var effort = new RecordingEffortLevelSetting { Current = EffortLevel.Max };
        await using var service = new ProviderSwitchService(config, Registry(), effortLevel: effort);

        service.SwitchTo("max-ok");

        effort.Current.Should().Be(EffortLevel.Max);
        effort.SetCalls.Should().Be(0, "支持 max 的模型不该被无谓降级");
    }

    [Fact]
    public async Task SwitchTo_WhenEffortBelowMax_Should_NotTouchIt() {
        var config = Config();
        var effort = new RecordingEffortLevelSetting { Current = EffortLevel.Medium };
        await using var service = new ProviderSwitchService(config, Registry(), effortLevel: effort);

        service.SwitchTo("no-max");

        effort.Current.Should().Be(EffortLevel.Medium, "只处理「停在 max」这一种情况，其余是用户自己的选择");
        effort.SetCalls.Should().Be(0);
    }

    [Fact]
    public async Task SwitchTo_WithoutAnyModelConfigured_Should_NotCallFastModeWithEmptyId() {
        var config = Config();
        config.Provider.ModelId = string.Empty;
        var fastMode = new RecordingFastModeService();
        await using var service = new ProviderSwitchService(config, Registry(), fastMode);

        var result = service.SwitchTo("no-model");

        result.Applied.Should().BeTrue("全新配置还没有主模型时也必须能切供应商");
        fastMode.PrimaryModelId.Should().BeEmpty("没有模型就不该写空模型台账");
    }

    [Fact]
    public async Task SwitchTo_WithoutEffortChannel_Should_NotThrow() {
        var config = Config();
        await using var service = new ProviderSwitchService(config, Registry());

        var result = service.SwitchTo("no-max");

        result.Applied.Should().BeTrue("没有 effort 通道（精简装配）不该让切换失败");
    }

    private static WorkflowConfig Config() => new() {
        Provider = new ProviderConfig {
            Vendor = "openai",
            Protocol = "openai-compatible",
            Endpoint = OpenAiEndpoint,
            ApiKey = "sk-openai",
            ModelId = "gpt-4o",
            Definition = Registry().TryGet("openai"),
        },
    };

    private static ProviderSwitchService Service(WorkflowConfig config) => new(config, Registry());

    private static ProviderSwitchService Service(WorkflowConfig config, IProviderEndpointSource endpointSource)
        => new(config, Registry(), endpointSource: endpointSource);

    private static IProviderDefinitionRegistry Registry() => new TestRegistry();

    /// <summary>测试注册表 — 用真实定义类（与 SettingsMapperTests 同一口径），不依赖全局 settings.json。</summary>
    private sealed class TestRegistry : IProviderDefinitionRegistry {
        private readonly Dictionary<string, IProviderDefinition> _definitions =
            new(StringComparer.OrdinalIgnoreCase) {
                ["openai"] = new OpenAiCompatibleProviderDefinition(new ModelConfigLoader(), "openai", "OPENAI_API_KEY"),
                ["anthropic"] = new AnthropicCompatibleProviderDefinition(new ModelConfigLoader(), "anthropic", "ANTHROPIC_API_KEY"),
                ["no-fast"] = new NoFastDefinition(),
                ["no-model"] = new NoDefaultModelDefinition(),
                ["no-max"] = new CapabilityDefinition("no-max", supportsMax: false),
                ["max-ok"] = new CapabilityDefinition("max-ok", supportsMax: true),
            };

        public IProviderDefinition? TryGet(string providerName) => _definitions.GetValueOrDefault(providerName);
        public bool Contains(string providerName) => _definitions.ContainsKey(providerName);
        public string[] GetRegisteredProviders() => _definitions.Keys.ToArray();
    }

    /// <summary>不支持快速模式的供应商定义 — 用来锁住「切到不支持 fast 的供应商会自动关闭」。</summary>
    private sealed class NoFastDefinition : IProviderDefinition {
        public VendorKind Vendor => VendorKind.OpenAi;
        public ProtocolKind Protocol => ProtocolKind.OpenAiCompatible;
        public string ProviderName => "no-fast";
        public string DisplayName => "No Fast";
        public string DefaultModelId => "no-fast-model";
        public string DefaultFastModelId => "no-fast-fast";
        public string? DefaultEndpoint => "https://no-fast.example/v1";
        public IEnumerable<ModelEntry> AvailableModels => [];
        public string? ResolveApiKeyFromEnv() => "sk-no-fast";
        public string? ApiKeyEnvironmentVariable => "NO_FAST_API_KEY";
        public string? EndpointEnvironmentVariable => null;
        public bool IsValid(ProviderConfig config) => true;
        public string GetBaseUrl(ProviderConfig config) => config.Endpoint ?? string.Empty;
        public string GetChatEndpoint(ProviderConfig config) => "chat/completions";
        public void ConfigureHttpClient(HttpClient client, ProviderConfig config) { }
        public bool SupportsFastMode(string modelId) => false;
    }

    /// <summary>没有默认模型的供应商定义 — 模拟全新配置 / 模型目录缺失。</summary>
    private sealed class NoDefaultModelDefinition : IProviderDefinition {
        public VendorKind Vendor => VendorKind.OpenAi;
        public ProtocolKind Protocol => ProtocolKind.OpenAiCompatible;
        public string ProviderName => "no-model";
        public string DisplayName => "No Model";
        public string DefaultModelId => string.Empty;
        public string DefaultFastModelId => string.Empty;
        public string? DefaultEndpoint => "https://no-model.example/v1";
        public IEnumerable<ModelEntry> AvailableModels => [];
        public string? ResolveApiKeyFromEnv() => "sk-no-model";
        public string? ApiKeyEnvironmentVariable => "NO_MODEL_API_KEY";
        public string? EndpointEnvironmentVariable => null;
        public bool IsValid(ProviderConfig config) => true;
        public string GetBaseUrl(ProviderConfig config) => config.Endpoint ?? string.Empty;
        public string GetChatEndpoint(ProviderConfig config) => "chat/completions";
        public void ConfigureHttpClient(HttpClient client, ProviderConfig config) { }
    }

    /// <summary>能力可配的定义 — 只用来锁「max effort 降级」的判据。</summary>
    private sealed class CapabilityDefinition(string name, bool supportsMax) : IProviderDefinition {
        public VendorKind Vendor => VendorKind.OpenAi;
        public ProtocolKind Protocol => ProtocolKind.OpenAiCompatible;
        public string ProviderName => name;
        public string DisplayName => name;
        public string DefaultModelId => $"{name}-model";
        public string DefaultFastModelId => $"{name}-fast";
        public string? DefaultEndpoint => $"https://{name}.example/v1";
        public IEnumerable<ModelEntry> AvailableModels => [];
        public string? ResolveApiKeyFromEnv() => "sk-test";
        public string? ApiKeyEnvironmentVariable => "TEST_API_KEY";
        public string? EndpointEnvironmentVariable => null;
        public bool IsValid(ProviderConfig config) => true;
        public string GetBaseUrl(ProviderConfig config) => config.Endpoint ?? string.Empty;
        public string GetChatEndpoint(ProviderConfig config) => "chat/completions";
        public void ConfigureHttpClient(HttpClient client, ProviderConfig config) { }
        public bool SupportsMaxEffort(string modelId) => supportsMax;
    }

    /// <summary>协议启用判定桩 — 默认全启用，可指定禁用集合。</summary>
    private sealed class StubProtocolEnablement(params ProtocolKind[] disabled) : IProtocolEnablement {
        public bool IsEnabled(ProtocolKind protocol) => !disabled.Contains(protocol);

        public bool TryDescribeDisabled(ProtocolKind protocol, out string reason) {
            if (IsEnabled(protocol)) {
                reason = string.Empty;
                return false;
            }

            reason = $"协议 '{protocol.ToValue()}' 未在 profile 消费点 'llm-providers' 中声明，已按配置拒绝。处置: 在 resources/profiles/base.yaml 补节点声明。";
            return true;
        }
    }

    /// <summary>端点来源桩 — 只关心「这个供应商有没有配置端点」。</summary>
    private sealed class StubEndpointSource(params (string Vendor, string Endpoint)[] configured) : IProviderEndpointSource {
        public bool TryGetEndpoint(string vendor, out string endpoint) {
            foreach (var (name, value) in configured) {
                if (string.Equals(name, vendor, StringComparison.OrdinalIgnoreCase)) {
                    endpoint = value;
                    return true;
                }
            }

            endpoint = string.Empty;
            return false;
        }
    }

    /// <summary>努力级别通道记录桩 — 只关心「当前值」与「被写过几次」。</summary>
    private sealed class RecordingEffortLevelSetting : IEffortLevelSetting {
        public EffortLevel Current { get; set; } = EffortLevel.Auto;
        public int SetCalls { get; private set; }

        public void Set(EffortLevel level) {
            SetCalls++;
            Current = level;
        }
    }

    /// <summary>IFastModeService 记录桩 — 只关心「谁被叫过、叫成什么」。</summary>
    private sealed class RecordingFastModeService : IFastModeService {
        public bool IsFastModeActive { get; set; }
        public string FastModelId { get; set; } = "fast-model";
        public string PrimaryModelId { get; private set; } = string.Empty;
        public int DeactivateCalls { get; private set; }

        public event EventHandler<FastModeChangedEventArgs>? FastModeChanged;

        public void Activate() {
            IsFastModeActive = true;
            FastModeChanged?.Invoke(this, new FastModeChangedEventArgs { IsFastModeActive = true });
        }

        public void Deactivate() {
            DeactivateCalls++;
            IsFastModeActive = false;
            FastModeChanged?.Invoke(this, new FastModeChangedEventArgs { IsFastModeActive = false });
        }

        public void Toggle() => IsFastModeActive = !IsFastModeActive;
        public void SetFastModel(string modelId) => FastModelId = modelId;
        public void SetPrimaryModel(string modelId) {
            // 与真实 FastModeService 同口径：空模型直接拒绝，防止调用方把空串写进台账
            ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
            PrimaryModelId = modelId;
        }
    }
}
