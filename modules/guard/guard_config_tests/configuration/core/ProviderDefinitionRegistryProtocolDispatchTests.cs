// JCC11003 抑制: 存量代码可空抑制, 后续逐步修复
namespace Guard.Tests.Configuration;

/// <summary>
/// ProviderDefinitionRegistry 协议分派测试 — 验证"配置大于代码"原则
///
/// 核心诉求:
/// - settings.json 配 protocol:"anthropic" 即走 AnthropicCompatibleProviderDefinition(新通用类)
/// - 供应商身份从 providerName 推导,DeepSeek 走 Anthropic 协议时 Vendor 仍为 DeepSeek
/// - anthropic-beta 头可配置:配了就发,DeepSeek 未配不发(安全),Anthropic 未配发默认(兼容)
/// - openai-compatible 协议路径不变(不破坏现有)
/// </summary>
public class ProviderDefinitionRegistryProtocolDispatchTests {
    private static IFileSystem CreateFs(string json) {
        var mock = new Mock<IFileSystem>();
        mock.Setup(x => x.FileExists(It.IsAny<string>())).Returns(true);
        mock.Setup(x => x.ReadAllText(It.IsAny<string>())).Returns(ValueTask.FromResult(json));
        mock.Setup(x => x.ReadAllTextAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(json);
        return mock.Object;
    }

    private static ModelConfigLoader CreateLoader() {
        var loader = new ModelConfigLoader();
        loader.ApplyProviders(new Dictionary<string, ModelProviderConfig>(StringComparer.OrdinalIgnoreCase) {
            ["deepseek"] = new ModelProviderConfig {
                DefaultModelId = "deepseek-v4-pro",
                Models = [new ModelItemConfig { Id = "deepseek-v4-pro", DisplayName = "DeepSeek V4 Pro", ContextWindow = 128000 }]
            },
            ["anthropic"] = new ModelProviderConfig {
                DefaultModelId = "claude-sonnet-4-5",
                Models = [new ModelItemConfig { Id = "claude-sonnet-4-5", DisplayName = "Claude Sonnet 4.5", ContextWindow = 200000 }]
            }
        });
        return loader;
    }

    #region 分派到新通用类验证

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void DeepSeek_WithAnthropicProtocol_ShouldDispatchToAnthropicCompatible_VendorPreserved() {
        var json = """{"vendor":{"deepseek":{"protocol":"anthropic","endpoint":"https://api.deepseek.com/anthropic","apiKeyEnvVar":"DEEPSEEK_API_KEY"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("deepseek");

        def.Should().NotBeNull();
        def!.Vendor.Should().Be(VendorKind.DeepSeek,
            "DeepSeek 走 Anthropic 协议时供应商身份保持,不因协议改变丢失(旧 AnthropicProviderDefinition 硬编码 Anthropic,此测试区分新旧)");
        def.Protocol.Should().Be(ProtocolKind.Anthropic);
        def.ProviderName.Should().Be("deepseek");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void DeepSeek_WithAnthropicProtocol_EndpointShouldBeFromConfig() {
        var json = """{"vendor":{"deepseek":{"protocol":"anthropic","endpoint":"https://api.deepseek.com/anthropic","apiKeyEnvVar":"DEEPSEEK_API_KEY"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("deepseek")!;
        var baseUrl = def.GetBaseUrl(new ProviderConfig { Endpoint = "https://api.deepseek.com/anthropic" });

        baseUrl.Should().Be("https://api.deepseek.com/anthropic/");
    }

    #endregion

    #region 内置预设与 settings.yml 的字段级合并（ADR 0197）

    /// <summary>
    /// 用户的 vendor 节点只覆盖它写了的字段：没写 endpoint 时必须保留内置预设端点。
    /// <para>曾经这里是整条替换（endpoint 读不到、defaultEndpoint 传 null），
    /// 于是 settings.yml 里写过的供应商在注册表里失去端点，Hub 目录与 /login 免配置链路一起断掉。</para>
    /// </summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: TryGet 结果由前置断言保证")]
    [Fact]
    public void UserVendorWithoutEndpoint_KeepsBuiltInPresetEndpoint() {
        var json = """{"vendor":{"deepseek":{"model":"deepseek-chat"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("deepseek")!;

        def.DefaultEndpoint.Should().Be("https://api.deepseek.com",
            "用户没写 endpoint 时不该把内置预设抹成空，否则 /login 免配置可用这条规则就失效了");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: TryGet 结果由前置断言保证")]
    [Fact]
    public void UserVendorWithEndpoint_OverridesPresetEndpoint() {
        var json = """{"vendor":{"deepseek":{"endpoint":"https://proxy.internal/v1"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        registry.TryGet("deepseek")!.DefaultEndpoint.Should().Be("https://proxy.internal/v1",
            "用户显式配置的端点永远赢过内置预设（配置大于代码）");
    }

    /// <summary>没写 protocol 时沿用内置预设协议 —— 曾经缺省填 openai-compatible，会把 anthropic 预设改成错误协议。</summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: TryGet 结果由前置断言保证")]
    [Fact]
    public void UserVendorWithoutProtocol_KeepsBuiltInPresetProtocol() {
        var json = """{"vendor":{"anthropic":{"model":"claude-sonnet-4-5"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("anthropic")!;

        def.Protocol.Should().Be(ProtocolKind.Anthropic,
            "协议缺省不该顶掉内置预设，否则按 OpenAI 线格式请求 Anthropic 端点必然 400");
        def.ApiKeyEnvironmentVariable.Should().Be("ANTHROPIC_API_KEY");
    }

    /// <summary>未核实端点的供应商（azure）禁止被合并逻辑凭空补出端点。</summary>
    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: TryGet 结果由前置断言保证")]
    [Fact]
    public void UserVendorForEndpointlessPreset_StillHasNoEndpoint() {
        var json = """{"vendor":{"azure":{"apiKeyEnvVar":"AZURE_OPENAI_API_KEY"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        registry.TryGet("azure")!.DefaultEndpoint.Should().BeNull(
            "Azure 端点是用户资源，合并逻辑不得凭猜测填值");
    }

    #endregion

    #region anthropic-beta 头可配置验证(配置大于代码)

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void DeepSeek_WithAnthropicProtocol_AndAnthropicBetaConfigured_ShouldSendBetaHeader() {
        var json = """{"vendor":{"deepseek":{"protocol":"anthropic","endpoint":"https://api.deepseek.com/anthropic","apiKeyEnvVar":"DEEPSEEK_API_KEY","anthropicBeta":"prompt-caching-2024-07-31"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("deepseek")!;
        using var client = new HttpClient();
        def.ConfigureHttpClient(client, new ProviderConfig { ApiKey = "sk-test" });

        client.DefaultRequestHeaders.TryGetValues("anthropic-beta", out var values).Should().BeTrue();
        values!.First().Should().Be("prompt-caching-2024-07-31",
            "用户配置的 anthropicBeta 原样发送,配置大于代码");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void DeepSeek_WithAnthropicProtocol_WithoutAnthropicBeta_ShouldNotSendBetaHeader() {
        var json = """{"vendor":{"deepseek":{"protocol":"anthropic","endpoint":"https://api.deepseek.com/anthropic","apiKeyEnvVar":"DEEPSEEK_API_KEY"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("deepseek")!;
        using var client = new HttpClient();
        def.ConfigureHttpClient(client, new ProviderConfig { ApiKey = "sk-test" });

        client.DefaultRequestHeaders.Contains("anthropic-beta").Should().BeFalse(
            "DeepSeek 未配 beta 时不发,避免不支持的 Anthropic beta 特性导致 400");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void Anthropic_WithAnthropicProtocol_WithoutBetaConfig_ShouldSendDefaultBetaHeader() {
        var json = """{"vendor":{"anthropic":{"protocol":"anthropic","apiKeyEnvVar":"ANTHROPIC_API_KEY"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("anthropic")!;
        using var client = new HttpClient();
        def.ConfigureHttpClient(client, new ProviderConfig { ApiKey = "sk-test" });

        client.DefaultRequestHeaders.TryGetValues("anthropic-beta", out var values).Should().BeTrue(
            "Anthropic 供应商未配 beta 时回退到默认 beta 串,保持 prompt caching 等特性兼容");
        values!.First().Should().NotBeNullOrEmpty();
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void Anthropic_WithAnthropicProtocol_AndBetaConfigured_ShouldUseConfiguredBeta() {
        var json = """{"vendor":{"anthropic":{"protocol":"anthropic","apiKeyEnvVar":"ANTHROPIC_API_KEY","anthropicBeta":"custom-beta-feature"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("anthropic")!;
        using var client = new HttpClient();
        def.ConfigureHttpClient(client, new ProviderConfig { ApiKey = "sk-test" });

        client.DefaultRequestHeaders.TryGetValues("anthropic-beta", out var values).Should().BeTrue();
        values!.First().Should().Be("custom-beta-feature",
            "Anthropic 供应商配了 beta 时用配置值,覆盖默认");
    }

    #endregion

    #region OpenAI 兼容协议路径不破坏验证

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void DeepSeek_WithOpenAiCompatibleProtocol_ShouldStillDispatchToOpenAiCompatible() {
        var json = """{"vendor":{"deepseek":{"protocol":"openai-compatible","apiKeyEnvVar":"DEEPSEEK_API_KEY"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("deepseek")!;

        def.Vendor.Should().Be(VendorKind.DeepSeek);
        def.Protocol.Should().Be(ProtocolKind.OpenAiCompatible,
            "OpenAI 兼容协议路径不变,不破坏现有行为");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void Anthropic_WithOpenAiCompatibleProtocol_ShouldDispatchToOpenAiCompatible() {
        var json = """{"vendor":{"anthropic":{"protocol":"openai-compatible","apiKeyEnvVar":"ANTHROPIC_API_KEY"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("anthropic")!;

        def.Protocol.Should().Be(ProtocolKind.OpenAiCompatible,
            "Anthropic 供应商也可配 openai-compatible 协议(配置大于代码)");
    }

    #endregion

    #region Azure 协议分派验证(配置驱动,无硬编码兜底)

    /// <summary>
    /// ADR 0197 改变口径：azure 已在 vendor_inferences.yml 内，故无需 settings 也注册；
    /// 但端点仍无内置值（必须 AZURE_OPENAI_ENDPOINT 或 vendor.azure.endpoint）。
    /// </summary>
    [Fact]
    public void Azure_WithoutSettingsConfig_ShouldComeFromBuiltInPreset_WithoutEndpoint() {
        var json = """{"vendor":{"deepseek":{"protocol":"openai-compatible"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("azure");

        def.Should().NotBeNull("azure 在 vendor_inferences.yml 内，按 ADR 0197 由内置预设注册");
        ArgumentNullException.ThrowIfNull(def);
        def.Protocol.Should().Be(ProtocolKind.Azure);
        def.DefaultEndpoint.Should().BeNull("Azure 端点是用户资源，禁止内置猜测值");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void Azure_WithAzureProtocol_ShouldUseAzureProviderDefinition() {
        var json = """{"vendor":{"azure":{"protocol":"azure","endpoint":"https://my-azure-proxy.com","apiKeyEnvVar":"AZURE_OPENAI_API_KEY"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("azure")!;

        def.Protocol.Should().Be(ProtocolKind.Azure,
            "settings.json 配 protocol=azure 时分派到 AzureProviderDefinition");
        def.ProviderName.Should().Be("azure");
    }

    [SuppressMessage("AotSafety", "JCC11003", Justification = "边界可空抑制: 反射/延迟初始化/解析保证非空")]
    [Fact]
    public void Azure_WithResponsesProtocol_ShouldUseOpenAiCompatibleWithResponsesEndpoint() {
        var json = """{"vendor":{"azure":{"protocol":"responses","endpoint":"https://my-azure-proxy.com","apiKeyEnvVar":"AZURE_OPENAI_API_KEY"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var def = registry.TryGet("azure")!;

        def.Protocol.Should().Be(ProtocolKind.OpenAiCompatible,
            "responses 协议通过 OpenAiCompatibleProviderDefinition 实现,GetChatEndpoint 按 config.ProtocolKind 分派");
        var config = new ProviderConfig { Endpoint = "https://my-azure-proxy.com", Protocol = "responses" };
        def.GetChatEndpoint(config).Should().Be("responses");
    }

    #endregion

    #region 构造函数同步初始化验证 — 修复 fire-and-forget 竞态

    /// <summary>
    /// 模拟异步延迟完成的 IFileSystem — 复现 fire-and-forget 竞态：
    /// 构造函数启动异步初始化但不等待，构造后立即查询时 _definitions 仍为空初始值。
    /// </summary>
    private static IFileSystem CreateDelayedFs(string json, int delayMs = 10) {
        var mock = new Mock<IFileSystem>();
        mock.Setup(x => x.FileExists(It.IsAny<string>())).Returns(true);
        mock.Setup(x => x.ReadAllText(It.IsAny<string>()))
            .Returns(() => new ValueTask<string>(Task.Delay(delayMs).ContinueWith(_ => json, TaskScheduler.Default)));
        mock.Setup(x => x.ReadAllTextAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(() => Task.Delay(delayMs).ContinueWith(_ => json, TaskScheduler.Default));
        return mock.Object;
    }

    [Fact]
    public void Constructor_WithAsyncRead_CompletesInitializationBeforeReturn() {
        var json = """{"vendor":{"deepseek":{"protocol":"openai-compatible","apiKeyEnvVar":"DEEPSEEK_API_KEY"}}}""";

        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateDelayedFs(json));

        // 构造后立即查询应能拿到已注册供应商 — 不应因 fire-and-forget 竞态返回空
        registry.GetRegisteredProviders().Should().NotBeEmpty(
            "构造函数必须同步完成初始化，调用方不应看到空注册表");
        registry.Contains("deepseek").Should().BeTrue();
    }

    #endregion

    #region 内置供应商预设打底 + settings.yml 覆盖（ADR 0197）

    /// <summary>settings.yml 不存在的文件系统 — 复现干净机器的首跑状态。</summary>
    private static IFileSystem CreateMissingFs() {
        var mock = new Mock<IFileSystem>();
        mock.Setup(x => x.FileExists(It.IsAny<string>())).Returns(false);
        return mock.Object;
    }

    [Fact]
    public void NoSettingsFile_Should_Still_Register_BuiltInVendors() {
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateMissingFs());

        foreach (var vendor in new[] { "openai", "anthropic", "deepseek", "zhipu", "azure" })
            registry.Contains(vendor).Should().BeTrue(
                $"ADR 0197：vendor_inferences.yml 里的 vendor 必须免配置注册，否则 /login {{vendor}} 在干净机器上直接拒绝");
    }

    [Theory]
    [InlineData("openai", "https://api.openai.com/v1/")]
    [InlineData("deepseek", "https://api.deepseek.com/")]
    [InlineData("zhipu", "https://open.bigmodel.cn/api/paas/v4/")]
    public void BuiltInVendor_WithoutEndpointConfig_ShouldUsePresetEndpoint(string vendor, string expectedBaseUrl) {
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateMissingFs());

        var definition = registry.TryGet(vendor);
        ArgumentNullException.ThrowIfNull(definition);

        var baseUrl = definition.GetBaseUrl(new ProviderConfig { Endpoint = null });

        baseUrl.Should().Be(expectedBaseUrl,
            "无 endpoint 时必须落在该供应商自己的端点，静默回退 api.openai.com 会把请求发到错误的服务商");
    }

    [Fact]
    public void SettingsVendor_Should_Override_BuiltInPreset() {
        // 内置把 deepseek 定为 openai-compatible；用户显式配 anthropic 协议必须赢
        var json = """{"vendor":{"deepseek":{"protocol":"anthropic","apiKeyEnvVar":"DEEPSEEK_API_KEY"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        var definition = registry.TryGet("deepseek");
        ArgumentNullException.ThrowIfNull(definition);

        definition.Protocol.Should().Be(ProtocolKind.Anthropic,
            "内置只是打底，配置大于内置");
    }

    [Fact]
    public void Vendor_Absent_From_Both_Preset_And_Settings_Should_Not_Be_Registered() {
        var json = """{"vendor":{"myproxy":{"protocol":"openai-compatible"}}}""";
        var registry = ProviderDefinitionRegistry.Create(CreateLoader(), CreateFs(json));

        registry.Contains("myproxy").Should().BeTrue("settings.yml 自定义 vendor 仍然有效");
        registry.Contains("bedrock").Should().BeFalse("既不在预设也不在配置里的 vendor 不应凭空出现");
    }

    #endregion
}