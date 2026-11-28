namespace Host.Tests.Adapters;

/// <summary>
/// TASK146 — 模型切换应用器：协议字符串（id / 别名 / <c>default</c>）→ 校验 → 写回 → 实际生效值。
/// <para>核心断言是「写回发生在运行期配置上」：只更新内存台账等于没切 —— 请求层读的是
/// <c>WorkflowConfig.Provider.ModelId</c>（四个 QueryService 每轮读一次）。</para>
/// <para>写回本身的进程内证据见 <c>FastModeServiceTests</c> 与 <c>OpenAIQueryServiceTests</c>；
/// 本文件锁的是「分辨率与拒绝口径」。</para>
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
        var applied = new List<string>();
        var applier = Build(models: ["gpt-4o", "gpt-4o-mini"], alias: ("mini", "gpt-4o-mini"), applied: applied);

        var result = applier("mini");

        result.Error.Should().BeNull();
        result.ModelId.Should().Be("gpt-4o-mini");
        applied.Should().ContainSingle().Which.Should().Be("gpt-4o-mini", "写回的必须是真实 id，不是别名");
    }

    /// <summary><c>default</c> 回落到当前供应商默认模型（对齐 /model default）。</summary>
    [Fact]
    public void Apply_DefaultSentinel_UsesProviderDefaultModel() {
        var applied = new List<string>();
        var applier = Build(models: ["gpt-4o"], defaultModel: "gpt-4o", applied: applied);

        var result = applier("default");

        result.ModelId.Should().Be("gpt-4o");
        applied.Should().ContainSingle().Which.Should().Be("gpt-4o");
    }

    /// <summary>未注册模型在控制面就拦住：等到回合请求失败才发现「名字打错了」已经晚了一轮。</summary>
    [Fact]
    public void Apply_UnregisteredModel_RejectsWithCandidatesAndRegistrationHint() {
        var applied = new List<string>();
        var applier = Build(models: ["gpt-4o", "gpt-4o-mini"], applied: applied);

        var result = applier("gpt-9-typo");

        result.ModelId.Should().BeNull();
        result.Error.Should().Contain("gpt-9-typo");
        result.Error.Should().Contain("GRD016", "要说清为什么不能等到请求期");
        result.Error.Should().Contain("gpt-4o", "错误信息要带已注册清单");
        result.Error.Should().Contain("models.json", "要告诉用户怎么把模型加进来");
        applied.Should().BeEmpty("校验没过就不许写回");
    }

    /// <summary>精简启动形态没有模型目录：与 /model 的「切换原样透传」降级一致，不能一律拒绝。</summary>
    [Fact]
    public void Apply_WithoutCatalog_PassesModelIdThrough() {
        var applied = new List<string>();
        var applier = Build(models: null, applied: applied);

        var result = applier("any-model");

        result.Error.Should().BeNull();
        result.ModelId.Should().Be("any-model");
        applied.Should().ContainSingle().Which.Should().Be("any-model");
    }

    /// <summary>无目录时 <c>default</c> 无从解析 → 明确拒绝，而不是写回字面量 "default"。</summary>
    [Fact]
    public void Apply_DefaultSentinelWithoutCatalog_Rejects() {
        var applied = new List<string>();
        var applier = Build(models: null, applied: applied);

        var result = applier("default");

        result.Error.Should().Contain("default");
        applied.Should().BeEmpty();
    }

    /// <summary>
    /// 快速模式开着时请求走快速模型 —— 此时回主模型就是在骗客户端。
    /// 回实际生效值 + 一条提醒，且仍然算成功（模型确实已写回）。
    /// </summary>
    [Fact]
    public void Apply_FastModeActive_ReportsFastModelAndWarning() {
        var applied = new List<string>();
        var applier = Build(models: ["gpt-4o"], applied: applied, fastModeActive: true, fastModelId: "gpt-4o-mini");

        var result = applier("gpt-4o");

        result.Error.Should().BeNull();
        result.ModelId.Should().Be("gpt-4o-mini", "下一轮请求真正会用的是快速模型");
        result.Warning.Should().Contain("快速模式");
        applied.Should().ContainSingle().Which.Should().Be("gpt-4o", "主模型仍要写回，关掉快速模式后立刻生效");
    }

    /// <summary>大小写不敏感：模型 id 在不同供应商目录里大小写不一致，不该因此拒绝。</summary>
    [Fact]
    public void Apply_ModelIdCaseInsensitive() {
        var applied = new List<string>();
        var applier = Build(models: ["gpt-4o-Mini"], applied: applied);

        var result = applier("GPT-4O-MINI");

        result.Error.Should().BeNull();
        applied.Should().ContainSingle();
    }

    /// <summary>
    /// 组装应用器：<paramref name="models"/> 为 <c>null</c> 表示「引擎无模型目录」（精简启动）。
    /// </summary>
    private static Func<string, JoinCode.Cli.Output.SdkModelSwitchResult> Build(
        string[]? models,
        List<string> applied,
        (string Input, string Id)? alias = null,
        string defaultModel = "",
        bool fastModeActive = false,
        string fastModelId = "") {
        var fastMode = new Mock<IFastModeService>();
        fastMode.SetupGet(s => s.IsFastModeActive).Returns(fastModeActive);
        fastMode.SetupGet(s => s.FastModelId).Returns(fastModelId);
        fastMode.Setup(s => s.SetPrimaryModel(It.IsAny<string>()))
            .Callback<string>(applied.Add);

        var services = new ServiceCollection();
        services.AddSingleton(fastMode.Object);
        services.AddSingleton(new WorkflowConfig {
            Provider = new ProviderConfig { Vendor = Vendor, ModelId = "current-model" },
        });

        if (models is not null) {
            var catalog = new Mock<IModelCatalog>();
            catalog.Setup(c => c.GetModelsForProvider(Vendor))
                .Returns([.. models.Select(id => new ModelEntry(id, id, 128_000))]);
            if (alias is { } pair) {
                catalog.Setup(c => c.ResolveAlias(pair.Input, Vendor)).Returns(pair.Id);
            }
            catalog.Setup(c => c.GetDefaultModelForProvider(Vendor)).Returns(defaultModel);
            services.AddSingleton(catalog.Object);
        }

        return JoinCode.Cli.Output.SdkModelSwitchApplier.Create(services.BuildServiceProvider())
            ?? throw new InvalidOperationException("应用器不该为 null：已注册 IFastModeService");
    }
}
