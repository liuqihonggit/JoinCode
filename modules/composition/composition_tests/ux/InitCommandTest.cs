namespace Composition.Tests.Commands;

/// <summary>
/// /init AI 模式结果分类 — ChatService 无内容时返回通用兜底文案而非 null，
/// 不能把兜底文案误报成“模型没有写文件”。
/// </summary>
[Collection("command-output")]
public sealed class InitCommandTest {
    [Fact]
    public async Task Execute_AiMode_FallbackResponse_ReportsModelUnavailable() {
        var fs = new InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/init-ai-fallback");
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("抱歉，我无法生成回复。");
        var services = new CommandServices {
            ChatService = chat.Object,
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = fs,
        };
        var context = new ChatCommandContext {
            Arguments = "",
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(services),
        };

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new InitCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("AI 未返回内容");
        output.Should().Contain("/init quick");
        output.Should().NotContain("没有写入");
    }
}