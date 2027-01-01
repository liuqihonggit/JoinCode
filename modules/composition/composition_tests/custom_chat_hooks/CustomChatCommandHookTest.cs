namespace Composition.Tests.Commands;

/// <summary>
/// 自定义斜杠命令（CustomChatCommand）接入 PreSkillShellCommand hook 测试 — 与 SkillToolHandlers 同一口径：
/// 总开关关闭 / hook 放行 / 无管理器 / 派发失败时展开结果与旧版一致；命中拒绝时内联 shell 片段从发送给模型的正文剥离。
/// </summary>
[Collection("command-output")]
public sealed class CustomChatCommandHookTest {
    private const string SlashName = "demo";
    private const string ContentTemplate = "先看状态：!`git status`，再执行：!`dotnet build`。$ARGUMENTS";
    private const string Arguments = "extra";

    private static string ExpectedOriginal => $"先看状态：!`git status`，再执行：!`dotnet build`。{Arguments}";

    private static (CustomChatCommand Command, ChatCommandContext Context, Mock<IChatService> Chat) Arrange(
        CustomCommand command,
        params Action<IServiceCollection>[] registrations) {
        var services = CommandTestHarness.CreateServices(configureDi: di => {
            foreach (var registration in registrations) registration(di);
        });
        var context = CommandTestHarness.CreateContext(services, arguments: Arguments);
        var chat = Mock.Get(services.ChatService);
        return (new CustomChatCommand(command), context, chat);
    }

    private static CustomCommand CreateCommand() => new() {
        Name = SlashName,
        Content = ContentTemplate,
        Description = "示例自定义命令",
    };

    private static async Task<string?> CaptureSentPromptAsync(
        CustomChatCommand command, ChatCommandContext context, Mock<IChatService> chat) {
        string? captured = null;
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, CancellationToken>((prompt, _) => captured = prompt)
            .ReturnsAsync("模型回复");
        await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));
        return captured;
    }

    private static IDisposable SwitchScope(string master, string strip) {
        var previousMaster = Environment.GetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK");
        var previousStrip = Environment.GetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK_STRIP");
        Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK", master);
        Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK_STRIP", strip);
        return new EnvRestore(previousMaster, previousStrip);
    }

    private sealed class EnvRestore(string? previousMaster, string? previousStrip) : IDisposable {
        public void Dispose() {
            Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK", previousMaster);
            Environment.SetEnvironmentVariable("JCC_PRE_SKILL_INLINE_HOOK_STRIP", previousStrip);
        }
    }

    [Fact]
    public async Task HookRefused_StripsInlineShellFromSentPrompt() {
        using var _ = SwitchScope("1", "1");
        const string cleaned = "先看状态：[已拒绝执行内联 Shell 命令: git status]，再执行：[已拒绝执行内联 Shell 命令: dotnet build]。extra";
        var manager = new Mock<IPreSkillShellCommandHookManager>();
        manager.Setup(m => m.CheckAsync(SlashName, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SkillShellDecision(cleaned, ["git status", "dotnet build"], "禁止执行 shell"));

        var (command, context, chat) = Arrange(CreateCommand(), di => di.AddSingleton<IPreSkillShellCommandHookManager>(manager.Object));

        var sent = await CaptureSentPromptAsync(command, context, chat);

        sent.Should().Be(cleaned);
        sent.Should().NotContain("!`git status`");
        sent.Should().NotContain("!`dotnet build`");
        sent.Should().Contain("[已拒绝执行内联 Shell 命令: git status]");
        manager.Verify(m => m.CheckAsync(SlashName, ExpectedOriginal, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HookPasses_SentPromptMatchesOriginal() {
        using var _ = SwitchScope("1", "1");
        var manager = new Mock<IPreSkillShellCommandHookManager>();
        manager.Setup(m => m.CheckAsync(SlashName, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SkillShellDecision(ExpectedOriginal, [], null));

        var (command, context, chat) = Arrange(CreateCommand(), di => di.AddSingleton<IPreSkillShellCommandHookManager>(manager.Object));

        var sent = await CaptureSentPromptAsync(command, context, chat);

        sent.Should().Be(ExpectedOriginal);
        manager.Verify(m => m.CheckAsync(SlashName, ExpectedOriginal, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task NoHookManager_SentPromptMatchesOriginalWithoutCrash() {
        using var _ = SwitchScope("1", "1");
        var (command, context, chat) = Arrange(CreateCommand());

        var sent = await CaptureSentPromptAsync(command, context, chat);

        sent.Should().Be(ExpectedOriginal);
    }

    [Fact]
    public async Task SwitchOff_SentPromptMatchesOriginal_ManagerNeverConsulted() {
        using var _ = SwitchScope("0", "1");
        var manager = new Mock<IPreSkillShellCommandHookManager>();
        manager.Setup(m => m.CheckAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("不应被调用"));

        var (command, context, chat) = Arrange(CreateCommand(), di => di.AddSingleton<IPreSkillShellCommandHookManager>(manager.Object));

        var sent = await CaptureSentPromptAsync(command, context, chat);

        sent.Should().Be(ExpectedOriginal);
        manager.Verify(m => m.CheckAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HookThrows_SentPromptMatchesOriginalWithoutCrash() {
        using var _ = SwitchScope("1", "1");
        var manager = new Mock<IPreSkillShellCommandHookManager>();
        manager.Setup(m => m.CheckAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("hook 编排失败"));

        var (command, context, chat) = Arrange(CreateCommand(), di => di.AddSingleton<IPreSkillShellCommandHookManager>(manager.Object));

        var sent = await CaptureSentPromptAsync(command, context, chat);

        sent.Should().Be(ExpectedOriginal);
    }
}
