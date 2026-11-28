namespace Host.Tests.Adapters;

/// <summary>
/// TASK150 — 模型切换应用器：协议字符串（id / 别名 / <c>default</c>）→ 校验 → 能力降级 → 写回 → 实际生效值。
/// <para>核心断言是「写回发生在运行期配置上」：只更新内存台账等于没切 —— 请求层读的是
/// <c>WorkflowConfig.Provider.ModelId</c>（四个 QueryService 每轮读一次）。</para>
/// <para>快速模式与 effort 的真相取自 <c>IExecutionSettingsProvider</c>（请求侧每轮读它），
/// 不是 <c>IFastModeService</c> 的界面台账 —— 两者会不同步。</para>
/// <para>写回本身的进程内证据见 <c>FastModeServiceTests</c> 与 <c>OpenAIQueryServiceTests</c>；
/// 本文件锁的是「分辨率、拒绝口径、降级行为」。</para>
/// </summary>
public sealed class SdkModelSwitchApplierTests {
    private const string Vendor = "openai";

    [Fact]
    public void Create_WithoutFastModeService_ReturnsNull() {
        var services = new ServiceCollection().BuildServiceProvider();

        JoinCode.Cli.Output.SdkModelSwitchApplier.Create(services).Should().BeNull(
            "没有模型切换入口就回 error，不能让控制面假装切了");
    }

    /// <summary>别名必须解析成真实 id 再写回 —— 否则请求层拿到 "mini" 会被 GRD016 拦下。</summary>
    [Fact]
    public void Apply_ResolvesAlias_BeforeWriteBack() {
        var fixture = Build(models: ["gpt-4o", "gpt-4o-mini"], alias: ("mini", "gpt-4o-mini"));

        var result = fixture.Applier("mini");

        result.Error.Should().BeNull();
        result.ModelId.Should().Be("gpt-4o-mini");
        fixture.Applied.Should().ContainSingle().Which.Should().Be("gpt-4o-mini", "写回的必须是真实 id，不是别名");
    }

    /// <summary><c>default</c> 回落到当前供应商默认模型（对齐 /model default）。</summary>
    [Fact]
    public void Apply_DefaultSentinel_UsesProviderDefaultModel() {
        var fixture = Build(models: ["gpt-4o"], defaultModel: "gpt-4o");

        var result = fixture.Applier("default");

        result.ModelId.Should().Be("gpt-4o");
        fixture.Applied.Should().ContainSingle().Which.Should().Be("gpt-4o");
    }

    /// <summary>未注册模型在控制面就拦住：等到回合请求失败才发现「名字打错了」已经晚了一轮。</summary>
    [Fact]
    public void Apply_UnregisteredModel_RejectsWithCandidatesAndRegistrationHint() {
        var fixture = Build(models: ["gpt-4o", "gpt-4o-mini"]);

        var result = fixture.Applier("gpt-9-typo");

        result.ModelId.Should().BeNull();
        result.Error.Should().Contain("gpt-9-typo");
        result.Error.Should().Contain("GRD016", "要说清为什么不能等到请求期");
        result.Error.Should().Contain("gpt-4o", "错误信息要带已注册清单");
        result.Error.Should().Contain("models.json", "要告诉用户怎么把模型加进来");
        fixture.Applied.Should().BeEmpty("校验没过就不许写回");
    }

    /// <summary>精简启动形态没有模型目录：与 /model 的「切换原样透传」降级一致，不能一律拒绝。</summary>
    [Fact]
    public void Apply_WithoutCatalog_PassesModelIdThrough() {
        var fixture = Build(models: null);

        var result = fixture.Applier("any-model");

        result.Error.Should().BeNull();
        result.ModelId.Should().Be("any-model");
        fixture.Applied.Should().ContainSingle().Which.Should().Be("any-model");
    }

    /// <summary>无目录时 <c>default</c> 无从解析 → 明确拒绝，而不是写回字面量 "default"。</summary>
    [Fact]
    public void Apply_DefaultSentinelWithoutCatalog_Rejects() {
        var fixture = Build(models: null);

        var result = fixture.Applier("default");

        result.Error.Should().Contain("default");
        fixture.Applied.Should().BeEmpty();
    }

    /// <summary>大小写不敏感：模型 id 在不同供应商目录里大小写不一致，不该因此拒绝。</summary>
    [Fact]
    public void Apply_ModelIdCaseInsensitive() {
        var fixture = Build(models: ["gpt-4o-Mini"]);

        var result = fixture.Applier("GPT-4O-MINI");

        result.Error.Should().BeNull();
        fixture.Applied.Should().ContainSingle();
    }

    /// <summary>
    /// 快速模式开着（且新模型支持快速模式）时，请求走快速模型 —— 回主模型就是在骗客户端。
    /// 回实际生效值 + 一条提醒，且仍然算成功（模型确实已写回）。
    /// </summary>
    [Fact]
    public void Apply_FastModeActive_ReportsFastModelAndWarning() {
        var fixture = Build(models: ["gpt-4o"], fastMode: true, fastModelId: "gpt-4o-mini");

        var result = fixture.Applier("gpt-4o");

        result.Error.Should().BeNull();
        result.ModelId.Should().Be("gpt-4o-mini", "下一轮请求真正会用的是快速模型");
        result.Warning.Should().Contain("快速模式");
        fixture.Applied.Should().ContainSingle().Which.Should().Be("gpt-4o", "主模型仍要写回，关掉快速模式后立刻生效");
        fixture.Config.FastMode.Should().BeTrue("新模型支持快速模式，不该动开关");
    }

    /// <summary>
    /// 降级 1（对齐 /model 的 handleFastModeAutoOff）：新模型不支持快速模式 → 关掉它。
    /// 关必须在 <c>config.FastMode</c> 上 —— 请求侧只读它，光改台账等于没关。
    /// </summary>
    [Fact]
    public void Apply_FastModeUnsupported_TurnsFastModeOffAndReportsPrimary() {
        var fixture = Build(models: ["no-fast-model"], fastMode: true, fastModelId: "gpt-4o-mini",
            supportsFastMode: false);

        var result = fixture.Applier("no-fast-model");

        result.Error.Should().BeNull();
        result.ModelId.Should().Be("no-fast-model", "快速模式被关掉后，主模型才是实际生效模型");
        result.Warning.Should().Contain("不支持快速模式");
        fixture.Config.FastMode.Should().BeFalse("请求侧读 config.FastMode，必须原地清掉");
        fixture.FastMode.Verify(s => s.Deactivate(), Times.Once, "界面台账也要同步关掉");
    }

    /// <summary>降级 2（对齐 /model 的 effortAutoDowngrade）：不支持 max effort → 降到 high。</summary>
    [Fact]
    public void Apply_MaxEffortUnsupported_DowngradesToHigh() {
        var fixture = Build(models: ["plain-model"], effortLevel: EffortLevel.Max, supportsMaxEffort: false);

        var result = fixture.Applier("plain-model");

        result.Error.Should().BeNull();
        result.ModelId.Should().Be("plain-model");
        result.Warning.Should().Contain("max effort");
        fixture.Settings.Object.EffortLevel.Should().Be(EffortLevel.High, "请求侧每轮读 EffortLevel，降级要写进设置");
    }

    /// <summary>支持 max effort 的模型不动 effort —— 降级只在真不支持时发生。</summary>
    [Fact]
    public void Apply_MaxEffortSupported_KeepsMax() {
        var fixture = Build(models: ["strong-model"], effortLevel: EffortLevel.Max, supportsMaxEffort: true);

        var result = fixture.Applier("strong-model");

        result.Warning.Should().BeNull();
        fixture.Settings.Object.EffortLevel.Should().Be(EffortLevel.Max);
    }

    /// <summary>没有执行设置提供者（精简启动）时，按「快速模式关闭」处理，不能因此崩或误报。</summary>
    [Fact]
    public void Apply_WithoutExecutionSettings_TreatsFastModeAsOff() {
        var fixture = Build(models: ["gpt-4o"], registerSettings: false);

        var result = fixture.Applier("gpt-4o");

        result.Error.Should().BeNull();
        result.ModelId.Should().Be("gpt-4o");
        result.Warning.Should().BeNull();
    }

    /// <summary>测试装置 — 一次装配里要同时断言「写回的 id」「config 上的开关」「settings 的 effort」。</summary>
    private sealed record Fixture(
        Func<string, JoinCode.Cli.Output.SdkModelSwitchResult> Applier,
        WorkflowConfig Config,
        Mock<IExecutionSettingsProvider> Settings,
        Mock<IFastModeService> FastMode,
        List<string> Applied);

    /// <summary>
    /// 组装应用器：<paramref name="models"/> 为 <c>null</c> 表示「引擎无模型目录」（精简启动）。
    /// </summary>
    private static Fixture Build(
        string[]? models,
        (string Input, string Id)? alias = null,
        string defaultModel = "",
        bool fastMode = false,
        string fastModelId = "",
        bool supportsFastMode = true,
        EffortLevel effortLevel = EffortLevel.Auto,
        bool supportsMaxEffort = true,
        bool registerSettings = true) {
        var applied = new List<string>();
        var fastModeService = new Mock<IFastModeService>();
        fastModeService.Setup(s => s.SetPrimaryModel(It.IsAny<string>())).Callback<string>(applied.Add);

        var settings = new Mock<IExecutionSettingsProvider>();
        settings.SetupGet(s => s.FastMode).Returns(fastMode);
        settings.SetupGet(s => s.FastModelId).Returns(fastModelId);
        settings.SetupProperty(s => s.EffortLevel, effortLevel);

        var config = new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = Vendor, ModelId = "current-model" },
            FastMode = fastMode,   // 与 settings 同源：现实中两者读的是同一个 config
        };

        var services = new ServiceCollection();
        services.AddSingleton(fastModeService.Object);
        services.AddSingleton(config);
        if (registerSettings) {
            services.AddSingleton(settings.Object);
        }

        if (models is not null) {
            var catalog = new Mock<IModelCatalog>();
            catalog.Setup(c => c.GetModelsForProvider(Vendor))
                .Returns([.. models.Select(id => new ModelEntry(id, id, 128_000))]);
            if (alias is { } pair) {
                catalog.Setup(c => c.ResolveAlias(pair.Input, Vendor)).Returns(pair.Id);
            }
            catalog.Setup(c => c.GetDefaultModelForProvider(Vendor)).Returns(defaultModel);
            // 能力判定默认放行，只有显式关掉才是「不支持」（否则每个用例都要写两遍）
            catalog.Setup(c => c.SupportsFastMode(It.IsAny<string>(), It.IsAny<string>())).Returns(supportsFastMode);
            catalog.Setup(c => c.SupportsMaxEffort(It.IsAny<string>(), It.IsAny<string>())).Returns(supportsMaxEffort);
            services.AddSingleton(catalog.Object);
        }

        var applier = JoinCode.Cli.Output.SdkModelSwitchApplier.Create(services.BuildServiceProvider())
            ?? throw new InvalidOperationException("应用器不该为 null：已注册 IFastModeService");
        return new Fixture(applier, config, settings, fastModeService, applied);
    }
}
