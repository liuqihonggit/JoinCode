namespace Host.Tests.ChatCommands;

/// <summary>Console/TerminalHelper 输出是进程全局态，含捕获的用例必须串行执行。</summary>
[Collection("ConsoleOutput")]
public sealed class GoalCommandExtraArgsTests {
    [Fact]
    public async Task Execute_ClearWithExtraArgs_ShouldNotClearGoal() {
        var registry = new Mock<IGoalRegistry>();
        var context = new ChatCommandContext {
            Arguments = "clear extra",
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
                GoalRegistry = registry.Object,
            }),
        };
        var originalOut = Console.Out;
        using var writer = new StringWriter();
        try {
            JoinCode.Cli.TerminalHelper.SetOut(writer);
            var result = await new GoalCommand().ExecuteAsync(context).ConfigureAwait(true);
            result.ShouldContinue.Should().BeTrue();
        } finally {
            JoinCode.Cli.TerminalHelper.SetOut(originalOut);
        }

        var output = writer.ToString();
        output.Should().Contain("未知参数: extra");
        output.Should().Contain("用法: /goal clear");
        output.Should().NotContain("目标已清除");
        registry.Verify(r => r.ClearAsync(It.IsAny<CancellationToken>()), Times.Never,
            "clear 收到拼错的额外参数时不能照常清除目标");
    }
}
