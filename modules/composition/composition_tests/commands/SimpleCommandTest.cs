namespace Composition.Tests.Commands;

/// <summary>
/// /simple 命令单元测试 — 未知参数不得静默切换精简模式
/// </summary>
[Collection("command-output")]
public sealed class SimpleCommandTest {
    [Fact]
    public async Task Execute_UnknownArg_DoesNotToggleAndShowsUsage() {
        var enabled = false;
        var service = new Mock<ISimpleModeService>();
        service.SetupGet(s => s.IsSimpleMode).Returns(() => enabled);
        service.Setup(s => s.Toggle()).Callback(() => enabled = !enabled).Returns(() => enabled);
        service.Setup(s => s.GetCurrentConfig()).Returns(new SimpleModeConfig());
        var commandServices = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
            SimpleModeService = service.Object,
        };
        var context = CommandTestHarness.CreateContext(commandServices, arguments: "bogus");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new SimpleCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        enabled.Should().BeFalse("拼错的参数不应触发 toggle");
        output.Should().Contain("未知参数: bogus");
        output.Should().Contain("/simple");
        // 参数被拒绝后继续打印「精简模式已禁用」会被读成动作结果（TASK231 真机）
        output.Should().NotContain("已禁用", "参数被拒绝时不应再输出状态行");
    }
}
