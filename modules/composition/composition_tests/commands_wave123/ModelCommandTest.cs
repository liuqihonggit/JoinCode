namespace Composition.Tests.Commands;

/// <summary>
/// /model 命令单元测试 — 覆盖无参非交互文本列表/info 与 ? 别名模型信息/default 恢复默认+持久化/
/// 直接 ID 切换/别名解析/FastModeService 缺失环境变量回退/FastMode 不支持自动关闭/
/// max effort 不支持降级 high/modelHistory 去重排序/catalog 缺失抛 [APP003](bug 登记快照)
/// </summary>
[Collection("command-output")]
public sealed class ModelCommandTest {
    private static Mock<IModelCatalog> CreateCatalog(
        string providerDisplayName = "OpenAI",
        string defaultModel = "default-model",
        string? aliasResolution = null,
        bool supportsFastMode = true,
        bool supportsMaxEffort = true,
        params string[] extraModels) {
        var catalog = new Mock<IModelCatalog>();
        catalog.Setup(c => c.GetProviderDisplayName(It.IsAny<string>())).Returns(providerDisplayName);
        var models = new List<ModelEntry> { new("model-a", "Model A", 200_000), new("model-b", "Model B", 128_000) };
        models.AddRange(extraModels.Select(id => new ModelEntry(id, id, 128_000)));
        catalog.Setup(c => c.GetModelsForProvider(It.IsAny<string>())).Returns(models.ToArray());
        catalog.Setup(c => c.EnsureCurrentModelInList(It.IsAny<ModelEntry[]>(), It.IsAny<string>()))
            .Returns((ModelEntry[] models, string _) => models);
        catalog.Setup(c => c.GetDefaultModelForProvider(It.IsAny<string>())).Returns(defaultModel);
        catalog.Setup(c => c.ResolveAlias(It.IsAny<string>(), It.IsAny<string>())).Returns(aliasResolution);
        catalog.Setup(c => c.SupportsFastMode(It.IsAny<string>(), It.IsAny<string>())).Returns(supportsFastMode);
        catalog.Setup(c => c.SupportsMaxEffort(It.IsAny<string>(), It.IsAny<string>())).Returns(supportsMaxEffort);
        return catalog;
    }

    private static Mock<IFastModeService> CreateFastMode(string primaryModel = "model-a", bool fastActive = false) {
        var fastMode = new Mock<IFastModeService>();
        fastMode.Setup(f => f.PrimaryModelId).Returns(primaryModel);
        fastMode.Setup(f => f.FastModelId).Returns("fast-model");
        fastMode.Setup(f => f.IsFastModeActive).Returns(fastActive);
        return fastMode;
    }

    private static (ModelCommand Command, ChatCommandContext Context, Mock<IExecutionSettingsProvider> Settings, Mock<IConfigurationService> Config) Arrange(
        string arguments,
        Mock<IModelCatalog>? catalog = null,
        Mock<IFastModeService>? fastMode = null,
        bool withConfigService = true,
        WorkflowConfig? workflowConfig = null) {
        var settings = new Mock<IExecutionSettingsProvider>();
        settings.SetupProperty(p => p.EffortLevel, EffortLevel.Auto);
        var config = new Mock<IConfigurationService>();
        config.Setup(c => c.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var services = CommandTestHarness.CreateServices(
            executionSettingsProvider: settings.Object,
            workflowConfig: workflowConfig,
            configureDi: di => {
                if (withConfigService) di.AddSingleton(config.Object);
                if (fastMode is not null) di.AddSingleton(fastMode.Object);
                if (catalog is not null) di.AddSingleton(catalog.Object);
            });
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new ModelCommand(), context, settings, config);
    }

    [Fact]
    public async Task Execute_NoArgs_EmptyPrimaryModel_ShowsUnsetInsteadOfBlank() {
        var catalog = CreateCatalog();
        catalog.Setup(c => c.GetModelsForProvider(It.IsAny<string>())).Returns([]);
        var (cmd, context, _, _) = Arrange("", catalog: catalog, fastMode: CreateFastMode(primaryModel: ""));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("当前模型: 未设置");
        output.Should().Contain("该供应商没有可用模型");
        output.Should().NotContain("1. 未设置");
    }

    [Fact]
    public async Task Execute_NoArgs_NoCredentialAndEmptyCatalog_ExplainsLogin() {
        var catalog = CreateCatalog();
        catalog.Setup(c => c.GetModelsForProvider(It.IsAny<string>())).Returns([]);
        var workflowConfig = new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = "openai", Protocol = "openai" }
        };
        var (cmd, context, _, _) = Arrange("", catalog: catalog, fastMode: CreateFastMode(primaryModel: ""), workflowConfig: workflowConfig);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("该供应商没有可用模型");
        output.Should().Contain("未配置模型凭据", "空模型列表且没有凭据时，不能把根因归到供应商能力");
        output.Should().Contain("/login", "应给出可执行的下一步");
    }

    [Fact]
    public async Task Execute_NoArgs_HubModeEmptyModels_PointsToDoctorNotVendor() {
        var catalog = CreateCatalog(providerDisplayName: "hub");
        catalog.Setup(c => c.GetModelsForProvider(It.IsAny<string>())).Returns([]);
        var workflowConfig = new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = "hub", Protocol = "hub" }
        };
        var (cmd, context, _, _) = Arrange("", catalog: catalog, fastMode: CreateFastMode(primaryModel: ""), workflowConfig: workflowConfig);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("/doctor", "Hub 模式下该找 /doctor 看 Hub 与凭据状态");
        output.Should().Contain("Hub 模式下 /vendor 不生效");
        output.Should().NotContain("或 /vendor 切换供应商后重试", "Hub 下 /vendor 不生效，不能再叫用户白切一遍");
        output.Should().NotContain("用 /model <model-id> 选择模型", "空目录选不到任何模型，尾部再叫用户选 id 是死路");
    }

    [Fact]
    public async Task Execute_Default_HubModeEmptyModels_PointsToDoctorNotModelId() {
        var catalog = CreateCatalog(defaultModel: "", providerDisplayName: "hub");
        catalog.Setup(c => c.GetModelsForProvider(It.IsAny<string>())).Returns([]);
        var workflowConfig = new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = "hub", Protocol = "hub" }
        };
        var (cmd, context, _, _) = Arrange("default", catalog: catalog, fastMode: CreateFastMode(primaryModel: ""), workflowConfig: workflowConfig);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("没有可用模型");
        output.Should().Contain("/doctor");
        output.Should().NotContain("请显式指定模型 id", "空目录里没有 id 可指定，应指向 /doctor 而不是 /model <id>");
    }

    [Fact]
    public async Task Execute_UnknownModel_HubModeEmptyModels_PointsToDoctorNotModelList() {
        var catalog = CreateCatalog(providerDisplayName: "hub");
        catalog.Setup(c => c.GetModelsForProvider(It.IsAny<string>())).Returns([]);
        var workflowConfig = new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = "hub", Protocol = "hub" }
        };
        var (cmd, context, _, _) = Arrange("gpt-4o", catalog: catalog, fastMode: CreateFastMode(primaryModel: ""), workflowConfig: workflowConfig);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知模型: gpt-4o");
        output.Should().Contain("当前没有可用模型");
        output.Should().Contain("/doctor");
        output.Should().NotContain("输入 /model 查看", "空目录再叫用户去 /model 看，看到的还是空列表");
    }

    [Fact]
    public async Task Execute_Info_NoCredential_ExplainsLogin() {
        var workflowConfig = new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = "openai", Protocol = "openai" }
        };
        var (cmd, context, _, _) = Arrange("info", catalog: CreateCatalog(), fastMode: CreateFastMode(), workflowConfig: workflowConfig);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("可用模型数: 2");
        output.Should().Contain("未配置模型凭据");
        output.Should().Contain("/login");
    }

    [Fact]
    public async Task Execute_Default_NoCredential_ExplainsLoginInsteadOfOnlyNoDefaultModel() {
        var workflowConfig = new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = "openai", Protocol = "openai" }
        };
        var (cmd, context, _, _) = Arrange("default", catalog: CreateCatalog(defaultModel: ""), fastMode: CreateFastMode(), workflowConfig: workflowConfig);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("没有默认模型");
        output.Should().Contain("未配置模型凭据");
        output.Should().Contain("/login");
    }

    [Fact]
    public async Task Execute_NoArgs_BlankVendor_FallsBackToDefaultProvider() {
        var workflowConfig = new WorkflowConfig { Provider = new ProviderConfig { Vendor = "" } };
        var (cmd, context, _, _) = Arrange("", catalog: CreateCatalog(), fastMode: CreateFastMode(), workflowConfig: workflowConfig);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("=== 模型列表 (OpenAI) ===");
        output.Should().NotContain("模型列表 ()");
    }

    [Fact]
    public async Task Execute_NoArgs_NonInteractive_ShowsTextModelList() {
        var (cmd, context, _, _) = Arrange("", catalog: CreateCatalog(), fastMode: CreateFastMode());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("=== 模型列表 (OpenAI) ===");
        output.Should().Contain("1. Model A");
        output.Should().Contain("2. Model B");
        output.Should().Contain("当前模型: model-a");
        output.Should().Contain("推理力度: auto | 快速模式: 关闭",
            "非交互(测试环境)回退文本列表模式,显示 effort 与 fast mode 状态");
    }

    [Fact]
    public async Task Execute_ListArg_ShowsSamePickerAsNoArgs() {
        var (cmd, context, _, _) = Arrange("list", catalog: CreateCatalog(), fastMode: CreateFastMode());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("=== 模型列表 (OpenAI) ===", "/model list 应等价于 /model 的查看列表");
        output.Should().NotContain("未知模型: list");
    }

    [Fact]
    public async Task Execute_Info_ShowsCurrentModelInfo() {
        var (cmd, context, _, _) = Arrange("info", catalog: CreateCatalog(), fastMode: CreateFastMode());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("=== 当前模型信息 ===");
        output.Should().Contain("供应商: OpenAI");
        output.Should().Contain("主模型: Model A");
        output.Should().Contain("快速模型: fast-model");
        output.Should().Contain("快速模式: 关闭");
        output.Should().Contain("推理力度: auto");
        output.Should().Contain("可用模型数: 2");
    }

    [Fact]
    public async Task Execute_QuestionMarkAlias_ShowsModelInfo() {
        var (cmd, context, _, _) = Arrange("?", catalog: CreateCatalog(), fastMode: CreateFastMode());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("=== 当前模型信息 ===", "? 应作为 info 的别名走模型信息分支");
    }

    [Fact]
    public async Task Execute_Default_SwitchesToDefaultModelAndPersists() {
        var catalog = CreateCatalog(defaultModel: "default-model");
        var fastMode = CreateFastMode();
        var (cmd, context, _, config) = Arrange("default", catalog: catalog, fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已恢复默认模型: default-model");
        fastMode.Verify(f => f.SetPrimaryModel("default-model"), Times.Once,
            "default 应把主模型切换为供应商默认模型");
        config.Verify(c => c.SetAsync("model", "default-model", It.IsAny<CancellationToken>()), Times.Once,
            "切换应持久化到 settings.json(键 model 对齐 TS userSettings)");
        config.Verify(c => c.SetAsync("modelHistory", "default-model", It.IsAny<CancellationToken>()), Times.Once,
            "首次切换应记录模型选择历史");
    }

    [Fact]
    public async Task Execute_Default_EmptyDefaultModel_ShowsWarningWithoutSwitch() {
        var catalog = CreateCatalog(defaultModel: "");
        var fastMode = CreateFastMode();
        var (cmd, context, _, config) = Arrange("default", catalog: catalog, fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("无法解析默认模型");
        output.Should().Contain("供应商 openai 没有默认模型", "目录存在但没有默认模型时，不能误报成目录不可用");
        fastMode.Verify(f => f.SetPrimaryModel(It.IsAny<string>()), Times.Never,
            "空默认模型不能写进运行态");
        config.Verify(c => c.SetAsync("model", It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_ModelId_PersistFailure_WarnsButSwitchesRuntime() {
        var fastMode = CreateFastMode();
        var (cmd, context, _, config) = Arrange("my-model", catalog: CreateCatalog(aliasResolution: null, extraModels: ["my-model"]), fastMode: fastMode);
        config.Setup(c => c.SetAsync("model", "my-model", It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已切换模型");
        output.Should().Contain("保存设置失败");
        fastMode.Verify(f => f.SetPrimaryModel("my-model"), Times.Once, "运行态切换仍然生效");
    }

    [Fact]
    public async Task Execute_ModelId_SwitchesAndPersists() {
        var fastMode = CreateFastMode();
        var (cmd, context, _, config) = Arrange("my-model", catalog: CreateCatalog(aliasResolution: null, extraModels: ["my-model"]), fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已切换模型: my-model");
        fastMode.Verify(f => f.SetPrimaryModel("my-model"), Times.Once);
        config.Verify(c => c.SetAsync("model", "my-model", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_SetVerb_SwitchesLikeBareModelId() {
        var fastMode = CreateFastMode();
        var (cmd, context, _, config) = Arrange("set my-model", catalog: CreateCatalog(aliasResolution: null, extraModels: ["my-model"]), fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已切换模型: my-model", "/model set <id> 应与裸模型 ID 等价");
        output.Should().NotContain("未知模型: set");
        fastMode.Verify(f => f.SetPrimaryModel("my-model"), Times.Once);
    }

    [Fact]
    public async Task Execute_UnknownModel_IsRejectedWithoutPersisting() {
        var fastMode = CreateFastMode();
        var (cmd, context, _, config) = Arrange("gpt-bogus", catalog: CreateCatalog(), fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知模型: gpt-bogus");
        fastMode.Verify(f => f.SetPrimaryModel(It.IsAny<string>()), Times.Never,
            "拼错的模型名不得切换运行时主模型");
        config.Verify(c => c.SetAsync("model", It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "拼错的模型名不得持久化进 settings");
    }

    [Fact]
    public async Task Execute_Alias_ResolvesToCanonicalModelId() {
        var catalog = CreateCatalog(aliasResolution: "claude-opus-4", extraModels: ["claude-opus-4"]);
        var fastMode = CreateFastMode();
        var (cmd, context, _, _) = Arrange("opus", catalog: catalog, fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("已切换模型: claude-opus-4", "别名应经 catalog 解析为规范模型 ID");
        fastMode.Verify(f => f.SetPrimaryModel("claude-opus-4"), Times.Once);
    }

    [Fact]
    public async Task Execute_WithoutFastModeService_SetsModelIdEnvVar() {
        var prevEnv = Environment.GetEnvironmentVariable(JccEnvVar.ModelId.ToValue());
        try {
            var (cmd, context, _, _) = Arrange("env-model", catalog: CreateCatalog(extraModels: ["env-model"]), fastMode: null, withConfigService: false);

            var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            result.ShouldContinue.Should().BeTrue();
            output.Should().Contain("已切换模型: env-model");
            Environment.GetEnvironmentVariable(JccEnvVar.ModelId.ToValue()).Should().Be("env-model",
                "FastModeService 缺失时应回退写 JCC_MODEL_ID 环境变量");
        } finally {
            Environment.SetEnvironmentVariable(JccEnvVar.ModelId.ToValue(), prevEnv);
        }
    }

    [Fact]
    public async Task Execute_FastModeUnsupportedModel_DeactivatesFastMode() {
        var catalog = CreateCatalog(supportsFastMode: false, extraModels: ["model-x"]);
        var fastMode = CreateFastMode(primaryModel: "model-a", fastActive: true);
        var (cmd, context, _, _) = Arrange("model-x", catalog: catalog, fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        fastMode.Verify(f => f.Deactivate(), Times.Once,
            "切换到不支持快速模式的模型应自动关闭 FastMode(对齐 TS handleFastModeAutoOff)");
        output.Should().Contain("模型 model-x 不支持快速模式，已自动关闭");
    }

    [Fact]
    public async Task Execute_MaxEffortUnsupportedModel_DowngradesToHigh() {
        var catalog = CreateCatalog(supportsMaxEffort: false, extraModels: ["model-x"]);
        var fastMode = CreateFastMode();
        var (cmd, context, settings, _) = Arrange("model-x", catalog: catalog, fastMode: fastMode);
        settings.Object.EffortLevel = EffortLevel.Max;

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        settings.Object.EffortLevel.Should().Be(EffortLevel.High,
            "切换到不支持 max effort 的模型应降级为 high(对齐 TS effortAutoDowngrade)");
        output.Should().Contain("模型 model-x 不支持 max effort，已降级为 high");
    }

    [Fact]
    public async Task Execute_ModelHistory_DeduplicatesAndMovesToFront() {
        var catalog = CreateCatalog(extraModels: ["a", "b", "c"]);
        var fastMode = CreateFastMode();
        var (cmd, context, _, config) = Arrange("b", catalog: catalog, fastMode: fastMode);
        config.Setup(c => c.GetAsync("modelHistory", It.IsAny<CancellationToken>()))
            .ReturnsAsync("a,b,c");

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        config.Verify(c => c.SetAsync("modelHistory", "b,c,a", It.IsAny<CancellationToken>()), Times.Once,
            "历史去重后把最新选择移到头部: a,b,c 切 b → b,c,a");
    }

    /// <summary>生产 bug 已修复(主代理): ModelCatalog 缺失(精简启动形态)时 /model &lt;id&gt;
    /// 别名解析降级原样透传 + 直切成功（能力判定保守跳过 — 不再抛 [APP003] 传播 REPL，
    /// 对齐 EffortCommand 降级先例）。</summary>
    [Fact]
    public async Task Execute_SwitchWithoutCatalog_SwitchesWithRawId() {
        var fastMode = CreateFastMode();
        var (cmd, context, _, _) = Arrange("some-model", catalog: null, fastMode: fastMode);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue("目录缺失属降级场景非命令失败");
        output.Should().Contain("已切换模型: some-model", "别名解析降级原样透传直切");
    }

    [Fact]
    public async Task Execute_ExtraTokens_ShowsUnknownArgumentsWithoutSwitching() {
        var (cmd, context, _, _) = Arrange("model-b extra", catalog: CreateCatalog(), fastMode: CreateFastMode());

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知参数: extra");
        output.Should().Contain("/model [list|model-id|default|info]");
        output.Should().NotContain("已切换模型", "多余 token 时输入有误，不能按第一个词静默切换");
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new ModelCommand();
        cmd.Name.Should().Be("model");
        cmd.Usage.Should().Be("/model [list|model-id|default|info]");
        cmd.ArgumentHint.Should().Be("[list|model-id|default|info]");
        cmd.Description.Should().Contain("切换或查看模型");
    }
}
