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

/// <summary>
/// /plan 参数守卫 — 拼错的选项不能被当成计划描述直接进入计划模式。
/// </summary>
[Collection("command-output")]
public sealed class PlanCommandTest {
    private static (ChatCommandContext Context, Mock<IPlanModeManager> PlanMode) Arrange(string arguments) {
        var planMode = new Mock<IPlanModeManager>();
        var di = new ServiceCollection();
        di.AddSingleton(planMode.Object);
        var commandServices = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = di.BuildServiceProvider(),
        };
        return (CommandTestHarness.CreateContext(commandServices, arguments: arguments), planMode);
    }

    [Theory]
    [InlineData("--force")]
    [InlineData("-x")]
    [InlineData("on --bogus")]
    [InlineData("on -x")]
    public async Task Execute_FlagLikeToggle_ShowsUnknownOptionWithoutEnteringPlanMode(string arguments) {
        var (context, planMode) = Arrange(arguments);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => new PlanCommand().ExecuteAsync(context));

        output.Should().Contain("未知选项:");
        output.Should().Contain("/plan");
        planMode.Verify(m => m.EnterPlanModeAsync(It.IsAny<string?>(), It.IsAny<List<JoinCode.Abstractions.Models.Plan.PlanStepInput>?>(), It.IsAny<CancellationToken>()),
            Times.Never, "伪选项不能被写成计划目标");
    }

    [Fact]
    public async Task Execute_OnHelpFlag_ShowsUsageWithoutEnteringPlanMode() {
        var (context, planMode) = Arrange("on --help");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => new PlanCommand().ExecuteAsync(context));

        output.Should().Contain("用法: /plan on [目标描述]");
        planMode.Verify(m => m.EnterPlanModeAsync(It.IsAny<string?>(), It.IsAny<List<JoinCode.Abstractions.Models.Plan.PlanStepInput>?>(), It.IsAny<CancellationToken>()),
            Times.Never, "/plan on --help 不能把 --help 当目标进入计划模式");
    }

    [Fact]
    public async Task Execute_OffWhenNotInPlanMode_ShowsFriendlyStateWithoutEngineError() {
        var (context, planMode) = Arrange("off");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => new PlanCommand().ExecuteAsync(context));

        output.Should().Contain("当前不在计划模式");
        output.Should().NotContain("Not currently in plan mode", "引擎英文内部错误不应直出给用户");
        planMode.Verify(m => m.ExitPlanModeAsync(It.IsAny<bool>(), It.IsAny<JoinCode.Abstractions.Models.Plan.AllowedPrompt[]?>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
