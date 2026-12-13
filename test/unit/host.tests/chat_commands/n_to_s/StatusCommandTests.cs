namespace Host.Tests.ChatCommands;

/// <summary>Console/TerminalHelper 输出是进程全局态，含捕获的用例必须串行执行。</summary>
[Collection("ConsoleOutput")]
public sealed class StatusCommandTests {
    [Fact]
    public void Name_Should_Be_status() {
        var cmd = new StatusCommand();
        cmd.Name.Should().Be("status");
    }

    [Fact]
    public void Description_Should_Not_Be_Empty() {
        var cmd = new StatusCommand();
        cmd.Description.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Usage_Should_Start_With_Slash() {
        var cmd = new StatusCommand();
        cmd.Usage.Should().StartWith("/status");
    }

    [Fact]
    public void IsHidden_Should_Be_False() {
        var cmd = new StatusCommand();
        cmd.IsHidden.Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteAsync_WithUnexpectedArgument_ShouldRejectBeforeRendering() {
        var cmd = new StatusCommand();
        var context = new ChatCommandContext {
            Arguments = "extra",
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
            }),
        };
        var originalOut = Console.Out;
        using var writer = new StringWriter();
        try {
            JoinCode.Cli.TerminalHelper.SetOut(writer);
            var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);
            result.ShouldContinue.Should().BeTrue();
        } finally {
            JoinCode.Cli.TerminalHelper.SetOut(originalOut);
        }

        var output = writer.ToString();
        output.Should().Contain("未知参数: extra");
        output.Should().Contain("/status（不接受参数）");
        output.Should().NotContain("概览", "拒绝参数后不应再渲染整页状态");
    }

    [Fact]
    public async Task ExecuteAsync_Should_Return_Continue() {
        var cmd = new StatusCommand();
        var catalog = new ModelCatalog(Core.Configuration.Providers.ProviderDefinitionRegistry.Create(new JoinCode.Abstractions.Configuration.Llm.ModelConfigLoader()));
        var mockProvider = new Mock<IServiceProvider>();
        mockProvider.Setup(p => p.GetService(typeof(IModelCatalog))).Returns(catalog);

        var context = new ChatCommandContext {
            Arguments = "",
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                ServiceProvider = mockProvider.Object,
                FileSystem = TestFileSystem.Current,
            }),
        };

        var result = await cmd.ExecuteAsync(context).ConfigureAwait(true);

        result.ShouldContinue.Should().BeTrue();
        result.IsHandled.Should().BeTrue();
    }
}