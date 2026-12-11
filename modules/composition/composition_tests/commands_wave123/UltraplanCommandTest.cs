namespace Composition.Tests.Commands;

/// <summary>
/// /ultraplan 参数守卫测试 — --steps 非法值 / 未知选项必须报错，不能静默按默认参数生成计划
/// </summary>
[Collection("command-output")]
public sealed class UltraplanCommandTest {
    private static (UltraplanCommand Command, Mock<IChatService> Chat, ChatCommandContext Context) Arrange(string arguments) {
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync("PLAN");
        var commandServices = new CommandServices {
            ChatService = chat.Object,
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
        };
        var context = CommandTestHarness.CreateContext(commandServices, arguments: arguments);
        return (new UltraplanCommand(), chat, context);
    }

    [Theory]
    [InlineData("目标 --steps abc")]
    [InlineData("目标 --steps")]
    [InlineData("目标 --steps 0")]
    [InlineData("目标 --steps=-2")]
    public async Task Execute_InvalidSteps_ShowsUsageWithoutCallingModel(string arguments) {
        var (cmd, chat, context) = Arrange(arguments);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("--steps 需要正整数");
        chat.Verify(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "参数非法时不能按默认步数发起计划请求");
    }

    [Fact]
    public async Task Execute_UnknownOption_ShowsErrorWithoutCallingModel() {
        var (cmd, chat, context) = Arrange("目标 --bogus");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知选项: --bogus");
        chat.Verify(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Execute_ValidSteps_UsesRequestedStepCount() {
        var (cmd, chat, context) = Arrange("目标 --steps=10");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("最大步骤: 10");
        chat.Verify(c => c.SendMessageAsync(
            It.Is<string>(p => p.Contains("maximum 10 steps")), It.IsAny<CancellationToken>()), Times.Once);
    }
}
