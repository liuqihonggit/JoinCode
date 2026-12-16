namespace Composition.Tests.Commands;

/// <summary>
/// /install 的确认门与 AI 调用型命令的兜底文案处理。
/// 确认必须真正经 ChatCommandContext.Confirm 完成（非交互模式明确取消），
/// ChatService 返回通用兜底时必须提示模型/网络不可用，不能原样打印成结果。
/// </summary>
[Collection("command-output")]
public sealed class InstallAndAiResponseFeedbackTest {
    private static CommandServices CreateServices(IChatService chat) => new() {
        ChatService = chat,
        CodeService = Mock.Of<ICodeService>(),
        PlanService = Mock.Of<IPlanService>(),
        FileSystem = TestFileSystem.Current,
    };

    private static ChatCommandContext CreateContext(CommandServices services, string args, Func<string, bool>? confirm) => new() {
        Arguments = args,
        CancellationToken = CancellationToken.None,
        Services = new CommandServiceProvider(services),
        Confirm = confirm,
    };

    [Fact]
    public async Task Install_NonInteractiveWithoutConfirm_CancelsWithoutModelCall() {
        var chat = new Mock<IChatService>();
        var context = CreateContext(CreateServices(chat.Object), "nodejs", confirm: null);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => new InstallCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("即将安装:");
        output.Should().Contain("nodejs");
        output.Should().Contain("安装需要交互确认");
        output.Should().Contain("已取消");
        chat.Verify(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "没有确认通道时不能直接调用模型执行安装");
    }

    [Fact]
    public async Task Install_ConfirmRejected_CancelsWithoutModelCall() {
        var chat = new Mock<IChatService>();
        var prompted = false;
        var context = CreateContext(CreateServices(chat.Object), "nodejs", confirm: _ => { prompted = true; return false; });

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => new InstallCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        prompted.Should().BeTrue("安装前必须真正询问一次确认");
        output.Should().Contain("安装已取消");
        chat.Verify(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Install_Confirmed_FallbackResponse_ReportsModelUnavailable() {
        string? capturedPrompt = null;
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, CancellationToken>((prompt, _) => capturedPrompt = prompt)
            .ReturnsAsync("抱歉，我无法生成回复。");
        var context = CreateContext(CreateServices(chat.Object), "nodejs", confirm: _ => true);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => new InstallCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        capturedPrompt.Should().Contain("nodejs");
        output.Should().Contain("未生成安装结果（模型或网络不可用）");
        output.Should().Contain("/status");
        output.Should().NotContain("抱歉，我无法生成回复");
    }

    [Fact]
    public async Task Install_Confirmed_NormalResponse_PrintsResult() {
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("已安装 nodejs 并验证版本 v22.0.0");
        var context = CreateContext(CreateServices(chat.Object), "nodejs", confirm: _ => true);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => new InstallCommand().ExecuteAsync(context));

        output.Should().Contain("已安装 nodejs 并验证版本 v22.0.0");
    }

    [Fact]
    public async Task Ultraplan_FallbackResponse_ReportsModelUnavailable() {
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("抱歉，我无法生成回复。");
        var context = CreateContext(CreateServices(chat.Object), "测试目标", confirm: null);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => new UltraplanCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("未生成计划（模型或网络不可用）");
        output.Should().NotContain("抱歉，我无法生成回复");
    }

    [Fact]
    public async Task Ultraplan_ExecuteFailure_PrintsDetailedError() {
        var chat = new Mock<IChatService>();
        var plan = new Mock<IPlanService>();
        plan.Setup(p => p.ExecutePlanWithResultAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlanExecutionResult {
                Success = false,
                Error = "HTTP 400: 凭据已被上游拒绝",
            });
        var services = new CommandServices {
            ChatService = chat.Object,
            CodeService = Mock.Of<ICodeService>(),
            PlanService = plan.Object,
            FileSystem = TestFileSystem.Current,
        };
        var context = CreateContext(services, "测试目标 --execute", confirm: null);

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => new UltraplanCommand().ExecuteAsync(context));

        output.Should().Contain("HTTP 400: 凭据已被上游拒绝");
        output.Should().NotContain("[BRN010]");
    }
}