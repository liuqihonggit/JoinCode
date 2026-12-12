namespace Host.Tests.ChatCommands;

/// <summary>Console/TerminalHelper 输出是进程全局态，含捕获的用例必须串行执行。</summary>
[Collection("ConsoleOutput")]
public sealed class AssistantCommandTests {
    [Fact]
    public async Task Execute_Status_ShouldPrintStateWithoutUnknownArgumentWarning() {
        var assistant = new Mock<IAssistantModeService>();
        assistant.Setup(a => a.IsAssistantModeEnabled).Returns(false);
        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(IAssistantModeService))).Returns(assistant.Object);

        var context = new ChatCommandContext {
            Arguments = "status",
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
            var result = await new AssistantCommand().ExecuteAsync(context).ConfigureAwait(true);
            result.ShouldContinue.Should().BeTrue();
        } finally {
            JoinCode.Cli.TerminalHelper.SetOut(originalOut);
        }

        var output = writer.ToString();
        output.Should().Contain("长期助手模式");
        output.Should().NotContain("未知参数: status", "/assistant status 是 Usage 中声明的合法查询动作");
    }
}
