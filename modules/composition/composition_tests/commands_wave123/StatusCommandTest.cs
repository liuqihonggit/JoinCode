namespace Composition.Tests.Commands;

/// <summary>
/// /status 命令单元测试 — 覆盖概览渲染(版本/工作目录/会话/Provider/模型)/消息历史统计(user/assistant 计数)/
/// Token 用量三分支(追踪器缺失/无数据/有数据)/快速模式模型替换/MCP 工具注册标记/模型目录缺失抛 [APP006]
/// <para>IModelCatalog/IFastModeService 经 DI 注入;ChatService/UsageTracker/ToolRegistry 经 CommandServices 注入
/// (harness 不支持的字段,故本地构造服务包)</para>
/// </summary>
[Collection("command-output")]
public sealed class StatusCommandTest {
    private static (StatusCommand Command, ChatCommandContext Context) Arrange(
        string arguments = "",
        Mock<IChatService>? chatService = null,
        Mock<IUsageTracker>? usageTracker = null,
        Mock<IModelCatalog>? modelCatalog = null,
        Mock<IFastModeService>? fastMode = null,
        Mock<IExecutionSettingsProvider>? executionSettings = null,
        WorkflowConfig? workflowConfig = null,
        IToolRegistry? toolRegistry = null,
        IFileSystem? fileSystem = null,
        Core.CostTracking.CostTracker? costTracker = null) {
        var catalog = modelCatalog ?? new Mock<IModelCatalog>();
        catalog.Setup(c => c.GetProviderDisplayName(It.IsAny<string>())).Returns("OpenAI");
        var fast = fastMode ?? new Mock<IFastModeService>();
        var services = new ServiceCollection();
        services.AddSingleton(catalog.Object);
        services.AddSingleton(fast.Object);
        var commandServices = new CommandServices {
            ChatService = (chatService ?? new Mock<IChatService>()).Object,
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = fileSystem ?? TestFileSystem.Current,
            ServiceProvider = services.BuildServiceProvider(),
            UsageTracker = usageTracker?.Object,
            ExecutionSettingsProvider = executionSettings?.Object,
            WorkflowConfig = workflowConfig ?? new WorkflowConfig(),
            ToolRegistry = toolRegistry,
            CostTracker = costTracker,
        };
        var context = CommandTestHarness.CreateContext(commandServices, arguments: arguments);
        return (new StatusCommand(), context);
    }

    private static List<ApiMessageRecord> CreateHistory() => [
        new() { Role = "user", Content = "你好", Timestamp = DateTime.UtcNow.AddMinutes(-5) },
        new() { Role = "assistant", Content = "你好，有什么可以帮你？", Timestamp = DateTime.UtcNow.AddMinutes(-4) },
        new() { Role = "user", Content = "继续", Timestamp = DateTime.UtcNow.AddMinutes(-1) },
    ];

    [Fact]
    public async Task Execute_FullOverview_RendersCoreSections() {
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CreateHistory());
        var (cmd, context) = Arrange(chatService: chat,
            workflowConfig: new WorkflowConfig { Provider = new ProviderConfig { Vendor = "openai" } });

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
        output.Should().Contain("版本:       ");
        output.Should().Contain($"工作目录:   {TestFileSystem.Current.GetCurrentDirectory()}");
        output.Should().Contain("会话ID:     test-session");
        output.Should().Contain("供应商:     OpenAI");
        output.Should().Contain("API密钥:");
        output.Should().Contain("未配置", "无 ProviderDefinitionRegistry 时 API Key 应显示未配置");
        output.Should().Contain("可用工具:", "标签要说明统计口径，原来叫 MCP工具: 401 个既像报错又像 401 错误码");
        output.Should().Contain("未注册", "ToolRegistry 缺失时应说明未注册");
        output.Should().Contain("总消息数:   3");
        output.Should().Contain("用户输入:   2");
        output.Should().Contain("AI回复:     1");
    }

    [Fact]
    public async Task Execute_EmptyVendor_ShouldFallbackToOpenAi() {
        // 真机（空配置）：配置里 Vendor 是空串，/status 显示「供应商: -」，
        // 但运行时实际回落到 openai；空串必须继续走默认值而不是当成供应商名。
        var (cmd, context) = Arrange(
            workflowConfig: new WorkflowConfig { Provider = new ProviderConfig { Vendor = "" } });

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("供应商:     OpenAI");
        output.Should().NotContain("供应商:     -");
    }

    [Fact]
    public async Task Execute_WithoutModel_ShowsSelectionHint() {
        // 真机（全新配置）：/status 只印「当前模型: -」，用户分不清是自己没配还是坏了。
        var catalog = new Mock<IModelCatalog>();
        catalog.Setup(c => c.GetModelsForProvider(It.IsAny<string>()))
            .Returns([new ModelEntry("gpt-4o", "GPT-4o", 128_000)]);
        var (cmd, context) = Arrange(modelCatalog: catalog);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未设置（用 /model <model-id> 选择）");
    }

    [Fact]
    public async Task Execute_WithoutModel_HubEmptyCatalog_PointsToDoctor() {
        var catalog = new Mock<IModelCatalog>();
        catalog.Setup(c => c.GetModelsForProvider(It.IsAny<string>())).Returns([]);
        var (cmd, context) = Arrange(
            modelCatalog: catalog,
            workflowConfig: new WorkflowConfig { Provider = new ProviderConfig { Vendor = "hub", Protocol = "hub" } });

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未设置（Hub 没有下发可用模型，运行 /doctor 查看）");
        output.Should().NotContain("用 /model <model-id> 选择", "Hub 空目录下选不到模型，不能再给这个提示");
    }

    [Fact]
    public async Task Execute_WithoutModel_EmptyCatalog_DoesNotTellUserToRunStatusAgain() {
        var catalog = new Mock<IModelCatalog>();
        catalog.Setup(c => c.GetModelsForProvider(It.IsAny<string>())).Returns([]);
        var (cmd, context) = Arrange(modelCatalog: catalog);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未设置（该供应商没有可用模型，运行 /login 配置凭据）");
        output.Should().NotContain("运行 /status 查看密钥状态", "/status 面板里不能叫用户再运行 /status");
    }

    [Fact]
    public async Task Execute_WithoutUsageTracker_ShowsTrackerUnavailable() {
        var (cmd, context) = Arrange(usageTracker: null);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("用量追踪器不可用");
        output.Should().NotContain("暂无 Token 用量数据");
    }

    [Fact]
    public async Task Execute_TrackerWithZeroTokens_ShowsNoDataHint() {
        var tracker = new Mock<IUsageTracker>();
        tracker.Setup(t => t.GetSessionStatistics(It.IsAny<SessionId>()))
            .Returns(new TokenUsageStatistics());
        var (cmd, context) = Arrange(usageTracker: tracker);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("暂无 Token 用量数据");
    }

    [Fact]
    public async Task Execute_TrackerWithUsage_ShowsTokenBreakdown() {
        var tracker = new Mock<IUsageTracker>();
        tracker.Setup(t => t.GetSessionStatistics(SessionId.From("test-session"))).Returns(new TokenUsageStatistics {
            TotalRequests = 2,
            TotalInputTokens = 100,
            TotalOutputTokens = 50,
        });
        var (cmd, context) = Arrange(usageTracker: tracker);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("输入: 100");
        output.Should().Contain("输出: 50");
        output.Should().Contain("总计: 150");
    }

    [Fact]
    public async Task Execute_ChatServiceFailure_DegradesToHistoryUnavailable() {
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("history broken"));
        var (cmd, context) = Arrange(chatService: chat);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("无法获取对话历史", "历史获取失败应降级提示而非中断命令");
    }

    [Fact]
    public async Task Execute_FastModeActive_ShowsFastModelId() {
        var fast = new Mock<IFastModeService>();
        fast.Setup(f => f.IsFastModeActive).Returns(true);
        fast.Setup(f => f.FastModelId).Returns("gpt-fast-4");
        fast.Setup(f => f.PrimaryModelId).Returns("gpt-main-4");
        var (cmd, context) = Arrange(fastMode: fast);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("快速模式:   开启");
        output.Should().Contain("当前模型:   gpt-fast-4", "快速模式激活时应展示快速模型而非主模型");
    }

    [Fact]
    public async Task Execute_WithEffortLevel_ShowsEffortRow() {
        var settings = new Mock<IExecutionSettingsProvider>();
        settings.SetupGet(s => s.EffortLevel).Returns(EffortLevel.High);
        var (cmd, context) = Arrange(executionSettings: settings);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("推理力度:   high");
    }

    [Fact]
    public async Task Execute_WithToolRegistry_ShowsMcpToolCount() {
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.GetAllToolsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<ToolName, IToolHandler> {
                [ToolName.Parse("a")] = Mock.Of<IToolHandler>(),
                [ToolName.Parse("b")] = Mock.Of<IToolHandler>(),
            });
        var (cmd, context) = Arrange(toolRegistry: registry.Object);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("可用工具:");
        output.Should().Contain("2 个（内置 + MCP）", "注册表存在但没有工具时不能说「已注册」，要报真实数量与口径");
    }

    [Fact]
    public async Task Execute_WithEmptyToolRegistry_ShowsZeroInsteadOfRegistered() {
        var registry = new Mock<IToolRegistry>();
        registry.Setup(r => r.GetAllToolsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<ToolName, IToolHandler>());
        var (cmd, context) = Arrange(toolRegistry: registry.Object);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("0 个");
        output.Should().NotContain("已注册", "空注册表与 /tools 的「没有注册的工具」必须一致");
    }

    [Fact]
    public async Task Execute_WithoutModelCatalog_ThrowsApp006() {
        var services = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
        };
        var context = CommandTestHarness.CreateContext(services);

        var act = () => CommandTestHarness.CaptureOutputAsync(() => new StatusCommand().ExecuteAsync(context));

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("*[APP006]*");
    }

    [Fact]
    public async Task Execute_HubProtocol_ShouldReportHubManagedNotMissing() {
        // 回归（真机：banner 显示 openai/gpt-4o-mini，/status 却告警「未配置」）——
        // Hub 托管时本地不存 Key，凭据真相在 auth.yml，不能落成「未配置」。
        var (cmd, context) = Arrange(
            workflowConfig: new WorkflowConfig {
                Provider = new ProviderConfig { Vendor = "openai", Protocol = ProtocolKind.Hub.ToValue(), ModelId = "gpt-4o-mini" },
            });

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("由本机 Hub 管理");
        output.Should().NotContain("未配置");
    }

    [Fact]
    public async Task Execute_LocalApiKey_ShouldReportConfigured() {
        var (cmd, context) = Arrange(
            workflowConfig: new WorkflowConfig {
                Provider = new ProviderConfig { Vendor = "openai", Protocol = ProtocolKind.OpenAiCompatible.ToValue(), ApiKey = "sk-test" },
            });

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("已配置");
        output.Should().NotContain("未配置");
    }

    [Fact]
    public void NameAndUsage_MetadataShouldBeConsistent() {
        var cmd = new StatusCommand();
        cmd.Name.Should().Be("status");
        cmd.Usage.Should().Be("/status");
        cmd.ExposeToMcp.Should().BeTrue("status 应暴露给 MCP");
    }
    [Fact]
    public async Task Execute_MonthlySpendDisabled_DoesNotShowMonthlyLine() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_MONTHLY_SPEND");
        var prevAlerts = Environment.GetEnvironmentVariable("JCC_MONTHLY_SPEND_ALERTS");
        try {
            Environment.SetEnvironmentVariable("JCC_MONTHLY_SPEND", "0");
            Environment.SetEnvironmentVariable("JCC_MONTHLY_SPEND_ALERTS", "0");
            await using var tracker = new CostTracker(new Mock<IFileOperationService>().Object, storagePath: "/test/status-monthly-off.json");
            tracker.SetModelCost("probe-model", 100m, 0m);
            tracker.RecordUsage("probe-model", 750, 0);
            var (cmd, context) = Arrange(costTracker: tracker);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().NotContain("月度花费");
        } finally {
            Environment.SetEnvironmentVariable("JCC_MONTHLY_SPEND", prevMaster);
            Environment.SetEnvironmentVariable("JCC_MONTHLY_SPEND_ALERTS", prevAlerts);
        }
    }

    [Fact]
    public async Task Execute_MonthlySpendEnabled_ShowsMonthlyLineAndWarning() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_MONTHLY_SPEND");
        var prevAlerts = Environment.GetEnvironmentVariable("JCC_MONTHLY_SPEND_ALERTS");
        try {
            Environment.SetEnvironmentVariable("JCC_MONTHLY_SPEND", "1");
            Environment.SetEnvironmentVariable("JCC_MONTHLY_SPEND_ALERTS", "1");
            await using var tracker = new CostTracker(new Mock<IFileOperationService>().Object, storagePath: "/test/status-monthly-on.json");
            tracker.SetModelCost("probe-model", 100m, 0m);
            tracker.RecordUsage("probe-model", 750, 0);
            var (cmd, context) = Arrange(costTracker: tracker);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("月度花费:   $75.00 / $100.00 USD（已用 75.0%）");
            output.Should().Contain("月度花费告警:");
            output.Should().Contain("已达 70% 告警线");
        } finally {
            Environment.SetEnvironmentVariable("JCC_MONTHLY_SPEND", prevMaster);
            Environment.SetEnvironmentVariable("JCC_MONTHLY_SPEND_ALERTS", prevAlerts);
        }
    }

    [Fact]
    public async Task Execute_MonthlySpendEnabled_UsesConfiguredBudgetCeiling() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_MONTHLY_SPEND");
        var prevAlerts = Environment.GetEnvironmentVariable("JCC_MONTHLY_SPEND_ALERTS");
        try {
            Environment.SetEnvironmentVariable("JCC_MONTHLY_SPEND", "1");
            Environment.SetEnvironmentVariable("JCC_MONTHLY_SPEND_ALERTS", "1");
            await using var tracker = new CostTracker(
                new Mock<IFileOperationService>().Object,
                storagePath: "/test/status-monthly-budget.json",
                budgetConfig: new BudgetConfig { DailyLimit = 10m, MonthlyLimit = 50m, TotalLimit = 500m });
            tracker.SetModelCost("probe-model", 100m, 0m);
            tracker.RecordUsage("probe-model", 400, 0);
            var (cmd, context) = Arrange(costTracker: tracker);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("月度花费:   $40.00 / $50.00 USD（已用 80.0%）");
            output.Should().Contain("已达 70% 告警线");
        } finally {
            Environment.SetEnvironmentVariable("JCC_MONTHLY_SPEND", prevMaster);
            Environment.SetEnvironmentVariable("JCC_MONTHLY_SPEND_ALERTS", prevAlerts);
        }
    }

    [Fact]
    public async Task Execute_MemoryIndexOverCap_AppendsCapLine() {
        var prevMaster = Environment.GetEnvironmentVariable("JCC_MEMORY_INDEX_CAP_WARNING");
        var prevPanel = Environment.GetEnvironmentVariable("JCC_MEMORY_INDEX_CAP_PANEL");
        try {
            Environment.SetEnvironmentVariable("JCC_MEMORY_INDEX_CAP_WARNING", "1");
            var chat = new Mock<IChatService>();
            chat.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(CreateHistory());
            var fs = TestFileSystem.Current;
            var memoryDir = System.IO.Path.Combine(fs.GetCurrentDirectory(), ".jcc", "memory");
            fs.CreateDirectory(memoryDir);
            await fs.WriteAllTextAsync(
                System.IO.Path.Combine(memoryDir, "MEMORY.md"),
                string.Join("\n", Enumerable.Range(0, 205).Select(i => $"- item {i}")),
                CancellationToken.None);
            var (cmd, context) = Arrange(chatService: chat, fileSystem: fs);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("记忆索引:");
            output.Should().Contain("超出加载上限");
        } finally {
            Environment.SetEnvironmentVariable("JCC_MEMORY_INDEX_CAP_WARNING", prevMaster);
            Environment.SetEnvironmentVariable("JCC_MEMORY_INDEX_CAP_PANEL", prevPanel);
        }
    }

}
