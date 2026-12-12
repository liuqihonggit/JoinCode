namespace Host.Tests.ChatCommands;

/// <summary>Console/TerminalHelper 输出是进程全局态，含捕获的用例必须串行执行。</summary>
[Collection("ConsoleOutput")]
public sealed class VoiceCommandTests {
    [Fact]
    public async Task Execute_Status_ShouldPrintStateWithoutUnknownArgumentWarning() {
        var voice = new Mock<IVoiceService>();
        voice.Setup(v => v.State).Returns(JoinCode.Abstractions.Models.Voice.VoiceRecordingState.Idle);
        voice.Setup(v => v.IsRecording).Returns(false);
        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(IVoiceService))).Returns(voice.Object);

        var context = new ChatCommandContext {
            Arguments = "status",
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(new CommandServices {
                ChatService = Mock.Of<IChatService>(),
                CodeService = Mock.Of<ICodeService>(),
                PlanService = Mock.Of<IPlanService>(),
                FileSystem = TestFileSystem.Current,
                ServiceProvider = provider.Object,
            }),
        };
        var originalOut = Console.Out;
        using var writer = new StringWriter();
        try {
            JoinCode.Cli.TerminalHelper.SetOut(writer);
            var result = await new VoiceCommand().ExecuteAsync(context).ConfigureAwait(true);
            result.ShouldContinue.Should().BeTrue();
        } finally {
            JoinCode.Cli.TerminalHelper.SetOut(originalOut);
        }

        var output = writer.ToString();
        output.Should().Contain("语音服务状态");
        output.Should().NotContain("未知参数: status", "/voice status 是 Usage 中声明的合法查询动作");
    }
}
