namespace Composition.Tests.Commands;

/// <summary>
/// /share 命令单元测试 — 分享内容只能包含用户/助手对话，系统提示词与工具载荷不得外泄
/// </summary>
[Collection("command-output")]
public sealed class ShareCommandTest {
    [Fact]
    public async Task Execute_WithSystemMessage_ShareContainsOnlyDialogue() {
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<ApiMessageRecord> {
            new() { Role = "system", Content = "内部系统提示词不要外泄" },
            new() { Role = "user", Content = "用户问题" },
            new() { Role = "assistant", Content = "助手回答" },
        });
        var services = new CommandServices {
            ChatService = chat.Object,
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
        };
        var context = CommandTestHarness.CreateContext(services);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ShareCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("用户问题").And.Contain("助手回答");
        output.Should().Contain("消息数: 2");
        output.Should().NotContain("内部系统提示词不要外泄", "分享预览不得包含系统提示词");
        output.Should().NotContain("⚙️ 系统");
    }

    [Fact]
    public async Task Execute_UnknownArgs_ShowsUsageWithoutReadingHistory() {
        var chat = new Mock<IChatService>();
        var services = new CommandServices {
            ChatService = chat.Object,
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
        };
        var context = CommandTestHarness.CreateContext(services, arguments: "bogus");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new ShareCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未知参数: bogus。用法: /share");
        chat.Verify(c => c.GetMessageListAsync(It.IsAny<CancellationToken>()), Times.Never,
            "拼错参数不能直接生成分享文件");
    }
}
