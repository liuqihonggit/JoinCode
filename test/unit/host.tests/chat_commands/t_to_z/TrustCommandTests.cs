namespace Host.Tests.ChatCommands;

/// <summary>Console/TerminalHelper 输出是进程全局态，含捕获的用例必须串行执行。</summary>
[Collection("ConsoleOutput")]
public sealed class TrustCommandTests {
    [Fact]
    public async Task Execute_RemoveWithPath_ShouldRejectInsteadOfPrintingGenericUsage() {
        var manager = new Mock<ITrustFolderManager>();
        manager.Setup(m => m.IsTrusted(It.IsAny<string>())).Returns(true);
        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(ITrustFolderManager))).Returns(manager.Object);

        var context = new ChatCommandContext {
            Arguments = "remove other-project",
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
            var result = await new TrustCommand().ExecuteAsync(context).ConfigureAwait(true);
            result.ShouldContinue.Should().BeTrue();
        } finally {
            JoinCode.Cli.TerminalHelper.SetOut(originalOut);
        }

        var output = writer.ToString();
        // 文案指向真实原因（子命令不接受参数），而不是「未知参数」——后者读起来像用户拼错了子命令
        output.Should().Contain("/trust remove 不接受参数（收到: other-project）");
        output.Should().Contain("它只操作当前工作区");
        output.Should().Contain("先在目标目录里打开 jcc");
        manager.Verify(m => m.Untrust(It.IsAny<string>()), Times.Never,
            "多余参数不能触发移除当前工作区信任");
    }
}
