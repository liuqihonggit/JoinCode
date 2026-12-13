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

    /// <summary>
    /// /goal status 是「查看状态」的自然写法：真机上它被当成初始提示，直接启动了一个新目标（新建 worktree + 自主循环）。
    /// </summary>
    [Fact]
    public async Task Execute_Status_ShouldListGoalsWithoutStartingNewGoal() {
        var registry = new Mock<IGoalRegistry>();
        registry.Setup(r => r.ListActiveGoalsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<GoalState>());
        var context = new ChatCommandContext {
            Arguments = "status",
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
        output.Should().Contain("当前没有活跃目标");
        registry.Verify(
            r => r.StartAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()),
            Times.Never,
            "/goal status 只查状态，不能启动新目标");
    }
}
