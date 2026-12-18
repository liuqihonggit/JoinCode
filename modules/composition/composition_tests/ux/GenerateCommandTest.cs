namespace Composition.Tests.Commands;

/// <summary>
/// /generate 参数解包回归：slash_call 传入 JSON 参数时只把描述送给模型，
/// 不能把整段 JSON 原文当代码生成提示词。
/// </summary>
[Collection("command-output")]
public sealed class GenerateCommandTest {
    [Fact]
    public async Task Execute_JsonArguments_UnwrapsDescriptionBeforeCallingCodeService() {
        var codeService = new Mock<ICodeService>();
        codeService.Setup(c => c.GenerateCodeAsync("创建一个类", It.IsAny<CancellationToken>()))
            .ReturnsAsync("class Demo {}");
        var services = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = codeService.Object,
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
        };
        var context = CommandTestHarness.CreateContext(services, arguments: "{\"description\":\"创建一个类\"}");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new GenerateCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        codeService.Verify(c => c.GenerateCodeAsync("创建一个类", It.IsAny<CancellationToken>()), Times.Once,
            "JSON 参数应解包成描述文本，而不是把 JSON 当提示词");
        output.Should().Contain("class Demo {}");
    }

    [Fact]
    public async Task Execute_QuotedDescription_StripsOuterQuotes() {
        var codeService = new Mock<ICodeService>();
        codeService.Setup(c => c.GenerateCodeAsync("带 空格 描述", It.IsAny<CancellationToken>()))
            .ReturnsAsync("class Quoted {}");
        var services = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = codeService.Object,
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
        };
        var context = CommandTestHarness.CreateContext(services, arguments: "\"带 空格 描述\"");

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(
            () => new GenerateCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        codeService.Verify(c => c.GenerateCodeAsync("带 空格 描述", It.IsAny<CancellationToken>()), Times.Once);
    }
}
