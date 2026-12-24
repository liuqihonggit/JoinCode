namespace Composition.Tests.Commands;

/// <summary>/goal_swarm 命令测试 — 参数解析、启动传递、空参/禁用开关拒绝。</summary>
[Collection("command-output")]
public sealed class GoalSwarmCommandTests {
    private static string StripAnsi(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"\x1B\[[0-9;]*m", string.Empty);

    private static (GoalSwarmCommand Command, ChatCommandContext Context, Mock<IGoalEngine> Engine) Arrange(string arguments) {
        var engine = new Mock<IGoalEngine>();
        engine
            .Setup(e => e.StartSwarmAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>(), It.IsAny<string?>()))
            .ReturnsAsync(new GoalState {
                GoalId = GoalId.From("goal-swarm-1"),
                Objective = "完成认证重构",
                Verification = "全部测试通过",
                Mode = GoalMode.Swarm,
                Status = GoalStatus.Pursuing,
            });
        var commandServices = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
            GoalEngine = engine.Object,
        };
        var context = new ChatCommandContext {
            Arguments = arguments,
            SessionId = SessionId.From("test-session"),
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(commandServices),
            Prompt = _ => "",
            ReadPassword = _ => "",
        };
        return (new GoalSwarmCommand(), context, engine);
    }

    [Fact]
    public async Task Execute_WithObjectiveAndOptions_PassesThemToStartSwarm() {
        var (cmd, context, engine) = Arrange("完成认证重构 --verify '全部测试通过' --constraint '不改公共API' --budget 5000");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        engine.Verify(e => e.StartSwarmAsync(
            "完成认证重构",
            It.Is<List<string>>(c => c.Count == 1 && c[0] == "不改公共API"),
            5000,
            null,
            It.IsAny<CancellationToken>(),
            "全部测试通过"), Times.Once);
        output.Should().Contain("/goal_swarm 已启动");
        output.Should().Contain("完成认证重构");
        output.Should().Contain("模式: 蜂群 DAG");
    }

    [Fact]
    public async Task Execute_EmptyArgs_ShowsUsageWithoutStarting() {
        var (cmd, context, engine) = Arrange("");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        engine.Verify(e => e.StartSwarmAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>(), It.IsAny<string?>()), Times.Never);
        StripAnsi(output).Should().Contain("用法: /goal_swarm <总目标>");
    }

    [Fact]
    public async Task Execute_WhenGoalSwarmFlagOff_RefusesWithoutStarting() {
        var envName = JoinCode.Abstractions.Configuration.FeatureFlags.FeatureFlagCatalog.Default
            .Flags[nameof(JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlag.GoalSwarm)].Env;
        var oldValue = Environment.GetEnvironmentVariable(envName);
        Environment.SetEnvironmentVariable(envName, "0");
        try {
            var (cmd, context, engine) = Arrange("完成认证重构");
            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            engine.Verify(e => e.StartSwarmAsync(It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>(), It.IsAny<string?>()), Times.Never);
            StripAnsi(output).Should().Contain("GoalSwarm 开关已关闭");
        } finally {
            Environment.SetEnvironmentVariable(envName, oldValue);
        }
    }
}