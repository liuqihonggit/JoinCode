namespace Composition.Tests.Commands;

[Collection("command-output")]
public sealed class RewindCommandTest {
    private static (string? Master, string? Report) SetSummarizeSwitches(string? master, string? report) {
        var previous = (
            Environment.GetEnvironmentVariable("JCC_REWIND_SUMMARIZE"),
            Environment.GetEnvironmentVariable("JCC_REWIND_SUMMARIZE_REPORT"));
        Environment.SetEnvironmentVariable("JCC_REWIND_SUMMARIZE", master);
        Environment.SetEnvironmentVariable("JCC_REWIND_SUMMARIZE_REPORT", report);
        return previous;
    }

    private static void RestoreSummarizeSwitches((string? Master, string? Report) previous) {
        Environment.SetEnvironmentVariable("JCC_REWIND_SUMMARIZE", previous.Master);
        Environment.SetEnvironmentVariable("JCC_REWIND_SUMMARIZE_REPORT", previous.Report);
    }

    private static List<ApiMessage> CreateDialogue(int turns) {
        var dialogue = new List<ApiMessage>();
        for (var i = 1; i <= turns; i++) {
            dialogue.Add(new ApiMessage(MessageRole.User, $"用户消息{i}"));
            dialogue.Add(new ApiMessage(MessageRole.Assistant, $"助手回复{i}"));
        }
        return dialogue;
    }

    private static (RewindCommand Command, ChatCommandContext Context, Mock<IChatService> Chat, Mock<IChatContextManager> ContextManager) Arrange(
        IReadOnlyList<ApiMessage> dialogue, string arguments) {
        var contextManager = new Mock<IChatContextManager>();
        contextManager.Setup(m => m.GetDialogueMessagesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(dialogue);
        var services = CommandTestHarness.CreateServices(configureDi: sp => sp.AddSingleton(contextManager.Object));
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new RewindCommand(), context, Mock.Get(services.ChatService), contextManager);
    }

    [Fact]
    public async Task Execute_NegativeIndex_ShowsInvalidIndexWithoutCallingService() {
        var previous = SetSummarizeSwitches(null, null);
        try {
            var services = CommandTestHarness.CreateServices();
            var context = CommandTestHarness.CreateContext(services, arguments: "-1");
            var chatService = Mock.Get(services.ChatService);

            var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => new RewindCommand().ExecuteAsync(context));

            result.ShouldContinue.Should().BeTrue();
            output.Should().Contain("无效消息索引: -1");
            output.Should().Contain("用法: /rewind [last|<n>|all]");
            chatService.Verify(c => c.RewindToMessageIndexAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never,
                "负数索引不是合法撤回目标，不应进入服务层");
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Help_ShowsSummarizeLineOnlyWhenMasterEnabled() {
        var previous = SetSummarizeSwitches(null, null);
        try {
            var (command, context, _, _) = Arrange([], "--help");
            var (_, outputOff) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));
            outputOff.Should().Contain("用法: /rewind [last|<n>|all]");
            outputOff.Should().NotContain("summarize");

            Environment.SetEnvironmentVariable("JCC_REWIND_SUMMARIZE", "1");
            var (commandOn, contextOn, _, _) = Arrange([], "--help");
            var (_, outputOn) = await CommandTestHarness.CaptureOutputAsync(() => commandOn.ExecuteAsync(contextOn));
            outputOn.Should().Contain("用法: /rewind [last|<n>|all|summarize <n>]");
            outputOn.Should().Contain("summarize <n> — 把前 n 条消息概括为摘要，保留其后的消息");
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Summarize_MasterOff_FallsBackToUnknownArgument() {
        var previous = SetSummarizeSwitches(null, "1");
        try {
            var (command, context, chat, contextManager) = Arrange(CreateDialogue(2), "summarize 2");

            var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

            result.ShouldContinue.Should().BeTrue();
            output.Should().Contain("未知参数: summarize 2");
            output.Should().NotContain("summarize <n> —");
            contextManager.Verify(m => m.GetDialogueMessagesAsync(It.IsAny<CancellationToken>()), Times.Never);
            chat.Verify(c => c.RewindToMessageIndexAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Summarize_WithoutBoundary_ShowsSubCommandUsage() {
        var previous = SetSummarizeSwitches("1", "1");
        try {
            var (command, context, chat, _) = Arrange(CreateDialogue(2), "summarize");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

            output.Should().Contain("用法: /rewind summarize <n>");
            chat.Verify(c => c.RewindToMessageIndexAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Summarize_NonNumericBoundary_ShowsInvalidIndex() {
        var previous = SetSummarizeSwitches("1", "1");
        try {
            var (command, context, chat, _) = Arrange(CreateDialogue(2), "summarize abc");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

            output.Should().Contain("无效消息索引: abc（必须为正整数）");
            chat.Verify(c => c.RewindToMessageIndexAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Summarize_ZeroBoundary_ShowsInvalidIndex() {
        var previous = SetSummarizeSwitches("1", "1");
        try {
            var (command, context, chat, _) = Arrange(CreateDialogue(2), "summarize 0");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

            output.Should().Contain("无效消息索引: 0（必须为正整数）");
            chat.Verify(c => c.RewindToMessageIndexAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Summarize_OutOfRange_ShowsRangeWithoutCallingService() {
        var previous = SetSummarizeSwitches("1", "1");
        try {
            var (command, context, chat, _) = Arrange(CreateDialogue(2), "summarize 5");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

            output.Should().Contain("消息索引 5 超出范围 [1, 4]");
            chat.Verify(c => c.RewindToMessageIndexAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Summarize_EmptyDialogue_ReportsNothingToSummarize() {
        var previous = SetSummarizeSwitches("1", "1");
        try {
            var (command, context, chat, _) = Arrange([], "summarize 1");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

            output.Should().Contain("当前没有可概括的对话");
            chat.Verify(c => c.RewindToMessageIndexAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Summarize_ContextManagerMissing_ReportsUnsupported() {
        var previous = SetSummarizeSwitches("1", "1");
        try {
            var services = CommandTestHarness.CreateServices();
            var context = CommandTestHarness.CreateContext(services, arguments: "summarize 2");
            var chat = Mock.Get(services.ChatService);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => new RewindCommand().ExecuteAsync(context));

            output.Should().Contain("当前环境不支持概括到此（缺少上下文管理器）");
            chat.Verify(c => c.RewindToMessageIndexAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Summarize_Success_TruncatesGeneratesAndRebuilds() {
        var previous = SetSummarizeSwitches("1", "1");
        try {
            var dialogue = CreateDialogue(2);
            var (command, context, chat, _) = Arrange(dialogue, "summarize 2");
            var calls = new List<string>();
            chat.Setup(c => c.RewindToMessageIndexAsync(2, It.IsAny<CancellationToken>()))
                .Callback(() => calls.Add("rewind"))
                .ReturnsAsync(RewindResult.Ok(RewindKind.TruncateToIndex, 2, 2));
            chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback(() => calls.Add("send"))
                .ReturnsAsync("<analysis>中间推理</analysis><summary>前两条摘要</summary>");
            string? capturedSummary = null;
            IReadOnlyList<ApiMessage>? preserved = null;
            chat.Setup(c => c.SummarizeHistoryUpToAsync(It.IsAny<string?>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()))
                .Callback<string?, IReadOnlyList<ApiMessage>, CancellationToken>((summary, messages, _) => {
                    capturedSummary = summary;
                    preserved = messages;
                    calls.Add("apply");
                })
                .Returns(Task.CompletedTask);

            var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

            result.ShouldContinue.Should().BeTrue();
            output.Should().Contain("正在概括前 2 条消息...");
            output.Should().Contain("已概括到此：前 2 条消息压成 1 条摘要，保留 2 条消息（当前共 3 条）");
            calls.Should().Equal("rewind", "send", "apply");
            var expectedPrompt = Core.Prompts.Templates.Memory.CompactPromptTemplate.GetPartialCompactPrompt(null, CompactDirection.UpTo);
            chat.Verify(c => c.SendMessageAsync(expectedPrompt, It.IsAny<CancellationToken>()), Times.Once);
            capturedSummary.Should().Be("摘要：\n前两条摘要");
            preserved.Should().NotBeNull();
            preserved!.Should().Equal(dialogue.Skip(2), "保留消息应原样复用同一批 ApiMessage（含元数据）");
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Summarize_ReportSubSwitchOff_ShowsShortReceipt() {
        var previous = SetSummarizeSwitches("1", "0");
        try {
            var (command, context, chat, _) = Arrange(CreateDialogue(2), "summarize 2");
            chat.Setup(c => c.RewindToMessageIndexAsync(2, It.IsAny<CancellationToken>()))
                .ReturnsAsync(RewindResult.Ok(RewindKind.TruncateToIndex, 2, 2));
            chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("<summary>前两条摘要</summary>");
            chat.Setup(c => c.SummarizeHistoryUpToAsync(It.IsAny<string?>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

            output.Should().Contain("已概括到此");
            output.Should().NotContain("压成 1 条摘要");
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Summarize_EmptyModelResponse_RestoresDialogue() {
        var previous = SetSummarizeSwitches("1", "1");
        try {
            var dialogue = CreateDialogue(2);
            var (command, context, chat, _) = Arrange(dialogue, "summarize 2");
            chat.Setup(c => c.RewindToMessageIndexAsync(2, It.IsAny<CancellationToken>()))
                .ReturnsAsync(RewindResult.Ok(RewindKind.TruncateToIndex, 2, 2));
            chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(string.Empty);
            IReadOnlyList<ApiMessage>? restored = null;
            var restoreSummary = "未调用";
            chat.Setup(c => c.SummarizeHistoryUpToAsync(It.IsAny<string?>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()))
                .Callback<string?, IReadOnlyList<ApiMessage>, CancellationToken>((summary, messages, _) => {
                    restoreSummary = summary ?? "<null>";
                    restored = messages;
                })
                .Returns(Task.CompletedTask);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

            output.Should().Contain("未生成摘要（模型或网络不可用），请用 /status 检查模型与凭据后重试");
            output.Should().Contain("已恢复原对话历史");
            output.Should().NotContain("已概括到此");
            restoreSummary.Should().Be("<null>", "回滚路径写入空摘要，只回放原对话");
            restored.Should().NotBeNull();
            restored!.Should().Equal(dialogue);
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Summarize_GenerationThrows_RestoresDialogue() {
        var previous = SetSummarizeSwitches("1", "1");
        try {
            var dialogue = CreateDialogue(2);
            var (command, context, chat, _) = Arrange(dialogue, "summarize 2");
            chat.Setup(c => c.RewindToMessageIndexAsync(2, It.IsAny<CancellationToken>()))
                .ReturnsAsync(RewindResult.Ok(RewindKind.TruncateToIndex, 2, 2));
            chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("boom"));
            IReadOnlyList<ApiMessage>? restored = null;
            chat.Setup(c => c.SummarizeHistoryUpToAsync(It.IsAny<string?>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()))
                .Callback<string?, IReadOnlyList<ApiMessage>, CancellationToken>((_, messages, _) => restored = messages)
                .Returns(Task.CompletedTask);

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

            output.Should().Contain("生成摘要失败");
            output.Should().Contain("boom");
            output.Should().Contain("已恢复原对话历史");
            output.Should().NotContain("已概括到此");
            restored.Should().NotBeNull();
            restored!.Should().Equal(dialogue);
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public async Task Summarize_RewindFails_ReportsFailureWithoutGenerating() {
        var previous = SetSummarizeSwitches("1", "1");
        try {
            var dialogue = CreateDialogue(2);
            var (command, context, chat, _) = Arrange(dialogue, "summarize 2");
            chat.Setup(c => c.RewindToMessageIndexAsync(2, It.IsAny<CancellationToken>()))
                .ReturnsAsync(RewindResult.Fail("索引越界"));

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

            output.Should().Contain("撤回失败：索引越界");
            chat.Verify(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            chat.Verify(c => c.SummarizeHistoryUpToAsync(It.IsAny<string?>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()), Times.Never);
        } finally {
            RestoreSummarizeSwitches(previous);
        }
    }

    [Fact]
    public void UsageMetadata_IncludesSummarize()
    {
        var command = new RewindCommand();

        command.Usage.Should().Be("/rewind [last|<n>|all|summarize <n>]");
        command.ArgumentHint.Should().Be("[last|<n>|all|summarize <n>]");
    }
}
