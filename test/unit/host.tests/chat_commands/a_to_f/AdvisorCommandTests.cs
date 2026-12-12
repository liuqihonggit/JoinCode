namespace Host.Tests.ChatCommands;

/// <summary>Console/TerminalHelper 输出是进程全局态，含捕获的用例必须串行执行。</summary>
[Collection("ConsoleOutput")]
public sealed class AdvisorCommandTests {
    [Fact]
    public async Task Execute_WithEmptyModelCatalog_ShouldWarnButStillPersist() {
        var advisor = new Mock<IAdvisorService>();
        advisor.Setup(a => a.GetIsAdvisorEnabledAsync()).ReturnsAsync(false);
        var loader = new Mock<IModelConfigLoader>();
        loader.Setup(l => l.GetAllModelIds()).Returns(Array.Empty<string>());
        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(IAdvisorService))).Returns(advisor.Object);
        provider.Setup(p => p.GetService(typeof(IModelConfigLoader))).Returns(loader.Object);

        var context = new ChatCommandContext {
            Arguments = "bogus",
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
                ServiceProvider = provider.Object,
            }),
        };
        var originalOut = Console.Out;
        using var writer = new StringWriter();
        try {
            JoinCode.Cli.TerminalHelper.SetOut(writer);
            var result = await new AdvisorCommand().ExecuteAsync(context).ConfigureAwait(true);
            result.ShouldContinue.Should().BeTrue();
        } finally {
            JoinCode.Cli.TerminalHelper.SetOut(originalOut);
        }

        writer.ToString().Should().Contain("无法校验顾问模型 bogus");
        advisor.Verify(a => a.SetAdvisorModel("bogus"), Times.Once,
            "没有模型清单时无法判断拼写，不能误拒绝合法自定义模型，但必须明确告诉用户未校验");
    }
}
