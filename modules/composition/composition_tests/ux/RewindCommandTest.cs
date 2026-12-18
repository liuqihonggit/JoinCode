namespace Composition.Tests.Commands;

[Collection("command-output")]
public sealed class RewindCommandTest {
    [Fact]
    public async Task Execute_NegativeIndex_ShowsInvalidIndexWithoutCallingService() {
        var services = CommandTestHarness.CreateServices();
        var context = CommandTestHarness.CreateContext(services, arguments: "-1");
        var chatService = Mock.Get(services.ChatService);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => new RewindCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("无效消息索引: -1");
        output.Should().Contain("用法: /rewind [last|<n>|all]");
        chatService.Verify(c => c.RewindToMessageIndexAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never,
            "负数索引不是合法撤回目标，不应进入服务层");
    }
}
