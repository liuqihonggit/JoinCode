namespace Composition.Tests.Commands;

/// <summary>
/// 高风险/隐藏命令的无参边界回归 — 额外参数不能被静默忽略。
/// <para>/clear 会换会话代并清空上下文；/ide status 等是只读视图，都不能把拼错参数当成功。</para>
/// </summary>
[Collection("command-output")]
public sealed class NoArgCommandBoundaryTest {
    [Fact]
    public async Task Clear_WithExtraArguments_DoesNotClearHistory() {
        var chat = new Mock<IChatService>();
        var services = new CommandServices {
            ChatService = chat.Object,
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
        };
        var context = CommandTestHarness.CreateContext(services, arguments: "extra");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => new ClearCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知参数: extra");
        output.Should().Contain("用法: /clear");
        chat.Verify(c => c.ClearHistoryAsync(It.IsAny<CancellationToken>()), Times.Never,
            "参数错误时不能清空聊天历史");
    }

    [Fact]
    public async Task IdeStatus_WithExtraArguments_RejectedWithoutQueryingIde() {
        var ide = new Mock<IIdeIntegrationService>();
        var services = CommandTestHarness.CreateServices(
            configureDi: di => di.AddSingleton(ide.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: "status extra");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => new IdeCommand().ExecuteAsync(context));

        output.Should().Contain("未知参数: extra");
        output.Should().Contain("用法: /ide");
        ide.Verify(i => i.DetectInstalledIdesDetailed(), Times.Never,
            "参数错误时不应执行 IDE 检测");
    }
}
