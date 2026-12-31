namespace Composition.Tests.Commands;

/// <summary>
/// /vendor 命令单元测试 — 覆盖无参/list/ls 别名列供应商并标记当前/未知供应商错误引导/
/// 相同供应商免切换/跨供应商切换(默认模型同步+profile 持久化)/无默认模型保持原模型/
/// WorkflowConfig 缺失引擎未就绪降级/catalog 缺失抛 [APP003](bug 登记快照)
/// </summary>
[Collection("command-output")]
public sealed class VendorCommandTest {
    private static Mock<IModelCatalog> CreateCatalog(string defaultModel = "test-model") {
        var catalog = new Mock<IModelCatalog>();
        catalog.Setup(c => c.GetDefaultModelForProvider(It.IsAny<string>())).Returns(defaultModel);
        return catalog;
    }

    private static Mock<IFastModeService> CreateFastMode() {
        var fastMode = new Mock<IFastModeService>();
        fastMode.Setup(f => f.PrimaryModelId).Returns("test-model");
        fastMode.Setup(f => f.IsFastModeActive).Returns(false);
        return fastMode;
    }

    private static WorkflowConfig CreateConfig(string vendor = "openai", string modelId = "test-model") => new() {
        Provider = new ProviderConfig { Vendor = vendor, ModelId = modelId },
    };

    private static (VendorCommand Command, ChatCommandContext Context, Mock<IConfigurationService> Config) Arrange(
        string arguments,
        Mock<IModelCatalog>? catalog = null,
        Mock<IFastModeService>? fastMode = null,
        WorkflowConfig? workflowConfig = null,
        Mock<IProviderSwitchService>? switchService = null,
        Mock<IProviderDefinitionRegistry>? providerRegistry = null) {
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var services = CommandTestHarness.CreateServices(
            workflowConfig: workflowConfig,
            configureDi: di => {
                di.AddSingleton(config.Object);
                if (fastMode is not null) di.AddSingleton(fastMode.Object);
                if (catalog is not null) di.AddSingleton(catalog.Object);
                if (switchService is not null) di.AddSingleton(switchService.Object);
                if (providerRegistry is not null) di.AddSingleton(providerRegistry.Object);
            });
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new VendorCommand(), context, config);
    }

    /// <summary>生产路径 — 装配里有 IProviderSwitchService 时整条切换交给它（协议/端点/定义一起换）。</summary>
    [Fact]
    public async Task Execute_WithSwitchService_DelegatesAndPrintsNotes() {
        var switchService = new Mock<IProviderSwitchService>();
        switchService.Setup(s => s.SwitchTo("deepseek"))
            .Returns(ProviderSwitchResult.Switched("deepseek", "ds-model", ["端点已跟随供应商。"]));
        var (cmd, context, config) = Arrange("deepseek", switchService: switchService, workflowConfig: CreateConfig());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已切换供应商: openai → deepseek（默认模型: ds-model）");
        output.Should().Contain("端点已跟随供应商。", "附加说明必须让用户看见，否则「切了但要点重启」的疑问又回来了");
        output.Should().NotContain("重启后完全生效", "走切换服务时协议与端点已即时生效，不该再提示重启");
        config.Verify(c => c.SetAsync(ConfigKeys.Profile, "deepseek", It.IsAny<CancellationToken>()), Times.Once,
            "切换服务只改内存配置，profile 持久化仍由命令负责");
    }

    [Fact]
    public async Task Execute_ListExtraArg_ShowsUsageInsteadOfUnknownVendor() {
        var (cmd, context, _) = Arrange("list extra", workflowConfig: CreateConfig());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用法: /vendor list");
        output.Should().NotContain("未知供应商: list extra");
    }

    [Fact]
    public async Task Execute_SetVerb_SwitchesLikeBareProvider() {
        var switchService = new Mock<IProviderSwitchService>();
        switchService.Setup(s => s.SwitchTo("deepseek"))
            .Returns(ProviderSwitchResult.Switched("deepseek", "ds-model", []));
        var (cmd, context, _) = Arrange("set deepseek", switchService: switchService, workflowConfig: CreateConfig());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已切换供应商: openai → deepseek", "/vendor set <provider> 应与裸供应商名等价");
        output.Should().NotContain("未知供应商: set");
    }

    [Fact]
    public async Task Execute_SwitchWhenVendorUnset_ShowsUnsetInsteadOfBlank() {
        var switchService = new Mock<IProviderSwitchService>();
        switchService.Setup(s => s.SwitchTo("deepseek"))
            .Returns(ProviderSwitchResult.Switched("deepseek", "ds-model", []));
        var (cmd, context, _) = Arrange("deepseek", switchService: switchService,
            workflowConfig: CreateConfig(vendor: "", modelId: ""));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("已切换供应商: 未设置 → deepseek", "全新配置 Vendor 为空串时不能显示成空白");
    }

    [Fact]
    public async Task Execute_PersistFailure_ShowsRestartWarning() {
        var switchService = new Mock<IProviderSwitchService>();
        switchService.Setup(s => s.SwitchTo("deepseek"))
            .Returns(ProviderSwitchResult.Switched("deepseek", "ds-model", []));
        var (cmd, context, config) = Arrange("deepseek", switchService: switchService, workflowConfig: CreateConfig());
        config.Setup(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("本次生效，但保存设置失败：重启后可能回退",
            "profile 写盘失败时不能只报切换成功");
    }

    /// <summary>Hub 托管下切换供应商会改回直连协议/端点 —— 必须明说已脱离 Hub 路由。</summary>
    [Fact]
    public async Task Execute_FromHubManaged_NotesLeavingHubRouting() {
        var switchService = new Mock<IProviderSwitchService>();
        switchService.Setup(s => s.SwitchTo("anthropic"))
            .Returns(ProviderSwitchResult.Switched("anthropic", "claude-x", []));
        var workflowConfig = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = "openai",
                Protocol = ProtocolKind.Hub.ToValue(),
                ModelId = "test-model",
            },
        };
        var (cmd, context, _) = Arrange("anthropic", switchService: switchService, workflowConfig: workflowConfig);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已退出 Hub 托管");
    }

    /// <summary>
    /// 端点可观测（TASK151 §8.1）— 切换后到底把请求发去哪，用户要能看见。
    /// <para>空端点不是缺陷：openai/anthropic 的定义默认端点就是 null（走协议内置地址），
    /// 关键是别让用户以为端点被切换弄丢了。</para>
    /// </summary>
    [Fact]
    public async Task Execute_WithSwitchService_PrintsEffectiveEndpoint() {
        var switchService = new Mock<IProviderSwitchService>();
        switchService.Setup(s => s.SwitchTo("deepseek"))
            .Returns(ProviderSwitchResult.Switched("deepseek", "ds-model", []));
        var workflowConfig = new WorkflowConfig {
            Provider = new ProviderConfig {
                Vendor = "openai",
                Protocol = "openai-compatible",
                ModelId = "test-model",
                Endpoint = null,
            },
        };
        var (cmd, context, _) = Arrange("deepseek", switchService: switchService, workflowConfig: workflowConfig);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("端点: 协议默认地址（openai-compatible）",
            "端点为空时要说明「走协议默认」，否则看起来像丢了配置");
    }

    [Fact]
    public async Task Execute_WhenEndpointPinnedByEnv_SaysWhereItCameFrom() {
        var switchService = new Mock<IProviderSwitchService>();
        switchService.Setup(s => s.SwitchTo("deepseek"))
            .Returns(ProviderSwitchResult.Switched("deepseek", "ds-model", []));
        var pinned = "http://127.0.0.1:18086/v1";
        var workflowConfig = new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = "openai", Protocol = "openai-compatible", ModelId = "test-model", Endpoint = pinned },
        };
        var (cmd, context, _) = Arrange("deepseek", switchService: switchService, workflowConfig: workflowConfig);
        var previous = Environment.GetEnvironmentVariable(JccEnvVar.Endpoint.ToValue());

        try {
            Environment.SetEnvironmentVariable(JccEnvVar.Endpoint.ToValue(), pinned);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain(pinned);
            output.Should().Contain("切换不覆盖", "钉住的端点不跟着换是设计如此，不说清会被当成 bug");
        } finally {
            Environment.SetEnvironmentVariable(JccEnvVar.Endpoint.ToValue(), previous);
        }
    }

    /// <summary>拒绝路径 — 切换服务拒绝时不半生效、不持久化，原样打印原因。</summary>
    [Fact]
    public async Task Execute_WithSwitchServiceRejected_PrintsReasonAndKeepsVendor() {
        var switchService = new Mock<IProviderSwitchService>();
        switchService.Setup(s => s.SwitchTo("deepseek"))
            .Returns(ProviderSwitchResult.Rejected("未知供应商 'deepseek'，可用值: openai。"));
        var workflowConfig = CreateConfig();
        var (cmd, context, config) = Arrange("deepseek", switchService: switchService, workflowConfig: workflowConfig);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知供应商 'deepseek'");
        workflowConfig.Provider.Vendor.Should().Be("openai", "拒绝不能半生效");
        config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "没切成就不能写 profile，否则下次启动会按一个没切成功的供应商起来");
    }

    [Fact]
    public async Task Execute_NoArgs_ListsAllVendorsWithCurrentMarker() {
        var (cmd, context, _) = Arrange("", workflowConfig: CreateConfig());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("=== 可用供应商 ===");
        output.Should().Contain("openai ← 当前", "当前供应商应带标记");
        output.Should().Contain("anthropic");
        output.Should().Contain("deepseek");
        output.Should().Contain("zhipu");
    }

    /// <summary>注册表存在时列表只显示已注册供应商 — 不能把选了必然报「未知供应商」的 bedrock/jev 列出来。</summary>
    [Fact]
    public async Task Execute_NoArgs_WithRegistry_FiltersUnregisteredVendors() {
        var registry = new Moq.Mock<IProviderDefinitionRegistry>();
        registry.Setup(r => r.GetRegisteredProviders()).Returns(["openai", "deepseek"]);
        var (cmd, context, _) = Arrange("", workflowConfig: CreateConfig(), providerRegistry: registry);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("openai ← 当前");
        output.Should().Contain("deepseek");
        output.Should().NotContain("bedrock");
        output.Should().NotContain("jev");
    }

    [Fact]
    public async Task Execute_NoArgs_HubManaged_ShowsCurrentProviderLine() {
        var config = new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = "hub", Protocol = ProtocolKind.Hub.ToValue() },
        };
        var (cmd, context, _) = Arrange("", workflowConfig: config);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前供应商: hub — Hub 托管", "hub 不在 VendorKind 枚举里，没有这行整页就没有任何「当前」标记");
        output.Should().NotContain("← 当前");
    }

    [Theory]
    [InlineData("list")]
    [InlineData("ls")]
    public async Task Execute_ListAliases_ListVendors(string arguments) {
        var (cmd, context, _) = Arrange(arguments, workflowConfig: CreateConfig());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("=== 可用供应商 ===", $"{arguments} 应作为列表别名");
        output.Should().Contain("openai ← 当前");
    }

    [Fact]
    public async Task Execute_UnknownVendor_ShowsErrorWithGuidance() {
        var (cmd, context, _) = Arrange("bogus", workflowConfig: CreateConfig());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知供应商: bogus。输入 /vendor 查看可用列表",
            "错误提示应携带正确写法引导(规则9)");
    }

    [Fact]
    public async Task Execute_SameVendor_ShowsNoSwitchNeeded() {
        var fastMode = CreateFastMode();
        var (cmd, context, config) = Arrange("openai", fastMode: fastMode, workflowConfig: CreateConfig());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("当前已是 openai，无需切换");
        config.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "相同供应商不应触发持久化");
    }

    [Fact]
    public async Task Execute_DifferentVendor_SwitchesAndSyncsDefaultModel() {
        var fastMode = CreateFastMode();
        var (cmd, context, config) = Arrange("deepseek", catalog: CreateCatalog(), fastMode: fastMode, workflowConfig: CreateConfig());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已切换供应商: openai → deepseek（默认模型: test-model）");
        var effectiveConfig = context.GetCommandServices().WorkflowConfig;
        effectiveConfig.Should().NotBeNull();
        Assert.NotNull(effectiveConfig);
        effectiveConfig.Provider.Vendor.Should().Be("deepseek", "切换应更新 WorkflowConfig 供应商");
        effectiveConfig.Provider.ModelId.Should().Be("test-model", "默认模型应跟随供应商切换(对齐 GUI SetVendorAsync 语义)");
        fastMode.Verify(f => f.SetPrimaryModel("test-model"), Times.Once);
        config.Verify(c => c.SetAsync(ConfigKeys.Profile, "deepseek", It.IsAny<CancellationToken>()), Times.Once,
            "切换应持久化 profile");
    }

    [Fact]
    public async Task Execute_SwitchWithoutDefaultModel_KeepsCurrentModelId() {
        var fastMode = CreateFastMode();
        var (cmd, context, config) = Arrange("deepseek", catalog: CreateCatalog(defaultModel: ""), fastMode: fastMode, workflowConfig: CreateConfig());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已切换供应商: openai → deepseek");
        output.Should().NotContain("默认模型:", "无默认模型时不应显示默认模型括号");
        var effectiveConfig = context.GetCommandServices().WorkflowConfig;
        Assert.NotNull(effectiveConfig);
        effectiveConfig.Provider.ModelId.Should().Be("test-model", "供应商无默认模型时应保持原模型 ID");
        fastMode.Verify(f => f.SetPrimaryModel(It.IsAny<string>()), Times.Never,
            "无默认模型时不应同步 FastModeService 主模型");
        config.Verify(c => c.SetAsync(ConfigKeys.Profile, "deepseek", It.IsAny<CancellationToken>()), Times.Once,
            "profile 持久化不受默认模型影响,始终执行");
    }

    [Fact]
    public async Task Execute_WithoutWorkflowConfig_ShowsEngineNotReady() {
        var (cmd, context, _) = Arrange("deepseek", workflowConfig: null);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue("WorkflowConfig 缺失应降级提示而非崩溃");
        output.Should().Contain("供应商切换失败: 引擎未就绪：缺少 WorkflowConfig");
    }

    /// <summary>生产 bug 已修复(主代理): ModelCatalog 缺失(精简启动形态)时 /vendor &lt;name&gt;
    /// 降级切换成功（默认模型保持原值不跟随 + profile 照常持久化 — 不再抛 [APP003] 传播 REPL，
    /// 对齐 ModelCommand/EffortCommand 降级先例）。</summary>
    [Fact]
    public async Task Execute_SwitchWithoutCatalog_SwitchesKeepingCurrentModel() {
        var (cmd, context, _) = Arrange("deepseek", catalog: null, workflowConfig: CreateConfig());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue("目录缺失属降级场景非命令失败");
        output.Should().Contain("已切换供应商", "目录缺失降级仍可切换 vendor");
        output.Should().NotContain("默认模型", "默认模型保持原值不跟随（目录缺失无法解析）");
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new VendorCommand();
        cmd.Name.Should().Be("vendor");
        cmd.Usage.Should().Be("/vendor [list|provider|set provider]");
        cmd.ArgumentHint.Should().Be("[list|provider|set provider]");
        cmd.Description.Should().Contain("供应商");
    }

    // === 自定义供应商（ADR 0255）：与 GUI 共用的共享档案层 + 开关二值回退 ===

    private static (ChatCommandContext Context, WorkflowConfig Config, Mock<IConfigurationService> ConfigService) ArrangeCustom(
        IFileSystem fs, string arguments, Mock<IProviderDefinitionRegistry>? registry = null) {
        var configService = new Mock<IConfigurationService>();
        configService.Setup(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var workflow = new WorkflowConfig { Provider = new ProviderConfig { Vendor = "openai", ModelId = "gpt-4o" } };
        var services = CommandTestHarness.CreateServices(
            fileSystem: fs,
            workflowConfig: workflow,
            configureDi: di => {
                di.AddSingleton(configService.Object);
                if (registry is not null) di.AddSingleton(registry.Object);
            });
        return (CommandTestHarness.CreateContext(services, arguments: arguments), workflow, configService);
    }

    private static VendorProfileInput CustomInput(string vendor = "my-deepseek", string apiKey = "sk-test-key") => new() {
        Vendor = vendor,
        Protocol = "openai-compatible",
        Endpoint = "https://api.deepseek.com",
        Model = "deepseek-chat",
        Effort = "high",
        ApiKey = SecretString.From(apiKey),
    };

    /// <summary>开启：/vendor add 落盘 vendors.yml + auth.yml，切到该供应商并把协议/端点/模型/思考深度写进运行配置。</summary>
    [Fact]
    public async Task Execute_AddCustomVendor_SavesVendorsYmlAndActivatesProfile() {
        var fs = new InMemoryFileSystem();
        var (context, config, configService) = ArrangeCustom(
            fs, "add my-deepseek openai-compatible https://api.deepseek.com deepseek-chat high sk-test-key");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => new VendorCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已保存自定义供应商：my-deepseek");
        output.Should().Contain("当前接入点：https://api.deepseek.com");
        fs.FileExists(VendorProfileStore.GetVendorsFilePath()).Should().BeTrue();
        (await fs.ReadAllTextAsync(AppDataConstants.Paths.AuthFilePath)).Should().Contain("my-deepseek");
        config.Provider.Should().NotBeNull();
        config.Provider!.Vendor.Should().Be("my-deepseek");
        config.Provider.Protocol.Should().Be("openai-compatible");
        config.Provider.Endpoint.Should().Be("https://api.deepseek.com");
        config.Provider.ModelId.Should().Be("deepseek-chat");
        configService.Verify(c => c.SetAsync(ConfigKeys.EffortLevel, "high", It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>总开关关闭：add/test/remove 都不执行，提示开关名且不落盘。</summary>
    [Fact]
    public async Task Execute_CustomCommands_WhenSwitchOff_DoNothingAndNameTheSwitch() {
        var fs = new InMemoryFileSystem();
        var previous = Environment.GetEnvironmentVariable("JCC_CUSTOM_VENDOR");
        Environment.SetEnvironmentVariable("JCC_CUSTOM_VENDOR", "false");
        try {
            foreach (var arguments in new[] {
                "add my-deepseek openai-compatible https://api.deepseek.com deepseek-chat",
                "test my-deepseek",
                "remove my-deepseek",
            }) {
                var (context, config, _) = ArrangeCustom(fs, arguments);
                var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => new VendorCommand().ExecuteAsync(context));
                output.Should().Contain("自定义供应商功能已关闭（开关 JCC_CUSTOM_VENDOR=false）");
                config.Provider.Should().NotBeNull();
                config.Provider!.Vendor.Should().Be("openai", "关闭时任何自定义命令都不得改运行配置");
            }
            fs.FileExists(VendorProfileStore.GetVendorsFilePath()).Should().BeFalse();
        } finally {
            Environment.SetEnvironmentVariable("JCC_CUSTOM_VENDOR", previous);
        }
    }

    /// <summary>子开关关闭：已保存的自定义供应商仍可列出，但 /vendor test 只提示不发起探测。</summary>
    [Fact]
    public async Task Execute_TestCustomVendor_WhenTestSwitchOff_ReportsSavedWithoutProbing() {
        var fs = new InMemoryFileSystem();
        await VendorProfileStore.SaveCustomAsync(fs, CustomInput());
        var previous = Environment.GetEnvironmentVariable("JCC_CUSTOM_VENDOR_TEST");
        Environment.SetEnvironmentVariable("JCC_CUSTOM_VENDOR_TEST", "false");
        try {
            var (context, _, _) = ArrangeCustom(fs, "test my-deepseek");
            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => new VendorCommand().ExecuteAsync(context));
            output.Should().Contain("连接测试已关闭（开关 JCC_CUSTOM_VENDOR_TEST=false）");
            output.Should().NotContain("正在测试 my-deepseek");
        } finally {
            Environment.SetEnvironmentVariable("JCC_CUSTOM_VENDOR_TEST", previous);
        }
    }

    /// <summary>remove：自定义供应商可删除并同步清 auth.yml；内置预设拒绝删除。</summary>
    [Fact]
    public async Task Execute_RemoveCustomVendor_DeletesDefinitionAndSecret_PresetIsRejected() {
        var fs = new InMemoryFileSystem();
        await VendorProfileStore.SaveCustomAsync(fs, CustomInput());

        var (removeContext, _, _) = ArrangeCustom(fs, "remove my-deepseek");
        var (_, removeOutput) = await CommandTestHarness.CaptureOutputAsync(() => new VendorCommand().ExecuteAsync(removeContext));
        removeOutput.Should().Contain("已删除自定义供应商: my-deepseek");
        (await VendorProfileStore.LoadCustomAsync(fs)).Should().BeEmpty();

        var (presetContext, _, _) = ArrangeCustom(fs, "remove openai");
        var (_, presetOutput) = await CommandTestHarness.CaptureOutputAsync(() => new VendorCommand().ExecuteAsync(presetContext));
        presetOutput.Should().Contain("内置预设供应商，不能删除");
    }

    /// <summary>list 展示合并目录：自定义项带「自定义 · 协议 · 接入点 · 模型 · 思考深度」后缀，预设项仍保留。</summary>
    [Fact]
    public async Task Execute_ListCustomVendor_ShowsMergedCatalogWithSuffix() {
        var fs = new InMemoryFileSystem();
        await VendorProfileStore.SaveCustomAsync(fs, CustomInput());
        var registry = new Mock<IProviderDefinitionRegistry>();
        registry.Setup(r => r.GetRegisteredProviders()).Returns(["openai", "anthropic", "deepseek"]);
        var (context, _, _) = ArrangeCustom(fs, "list", registry);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => new VendorCommand().ExecuteAsync(context));

        output.Should().Contain("my-deepseek（自定义 · openai-compatible · https://api.deepseek.com · 模型 deepseek-chat · 思考深度 high）");
    }
}
