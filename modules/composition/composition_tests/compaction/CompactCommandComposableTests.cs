namespace Composition.Tests.Commands;

/// <summary>
/// /compact 与 DSG085 组合式持久化压缩编排的接线测试 — 手动压缩优先读取规范历史并走统一管线，
/// 未切窗时回落既有单发摘要。
/// </summary>
[Collection("command-output")]
public sealed class CompactCommandComposableTests : IDisposable {
    public CompactCommandComposableTests() => JccCompactionRuntime.Reset();

    public void Dispose() => JccCompactionRuntime.Reset();

    [Fact]
    public async Task Execute_WithComposableService_UsesCanonicalHistoryAndSkipsLegacySummary() {
        JccCompactionRuntime.SetStrategy(CompactionStrategy.MapReduce);
        var (command, context, chat, composable, captured) = Arrange(switched: true);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("上下文已压缩");
        captured.Should().ContainSingle();
        captured[0].Strategy.Should().Be(CompactionStrategy.MapReduce);
        captured[0].Trigger.Should().Be(Core.Context.Compact.CompactTrigger.Manual);
        captured[0].Messages.Should().ContainSingle().Which.Content.Should().Be("CANONICAL-RAW");
        chat.Verify(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "组合式管线切窗成功后不应再调用单发摘要模型");
        chat.Verify(c => c.CompactHistoryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        composable.Verify(c => c.ExecuteAsync(It.IsAny<ComposableCompactionRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_ComposableServiceNotSwitched_FallsBackToLegacySummary() {
        JccCompactionRuntime.SetStrategy(CompactionStrategy.MapReduce);
        var (command, context, chat, composable, _) = Arrange(switched: false);

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("上下文已压缩");
        chat.Verify(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        chat.Verify(c => c.CompactHistoryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        composable.Verify(c => c.ExecuteAsync(It.IsAny<ComposableCompactionRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_StructuredProposal_PassesProposalToComposableService() {
        JccCompactionRuntime.SetStrategy(CompactionStrategy.MapReduce);
        var (command, context, _, composable, captured) = Arrange(
            switched: true,
            arguments: "{\"goal\":\"保留接口契约\",\"focus\":[\"认证\"],\"preserve\":[\"PIN-9\"],\"strategy\":\"map-reduce\",\"targetTokens\":4000}");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("上下文已压缩");
        captured.Should().ContainSingle();
        captured[0].Proposal.Goal.Should().Be("保留接口契约");
        captured[0].Proposal.Focus.Should().Equal("认证");
        captured[0].Proposal.Preserve.Should().Equal("PIN-9");
        captured[0].Proposal.StrategyHint.Should().Be(CompactionStrategyHint.MapReduce);
        captured[0].Proposal.TargetTokens.Should().Be(4000);
        composable.Verify(c => c.ExecuteAsync(It.IsAny<ComposableCompactionRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Execute_StructuredProposalNotSwitched_UsesBuiltInstructionsForLegacySummary() {
        JccCompactionRuntime.SetStrategy(CompactionStrategy.MapReduce);
        var (command, context, chat, _, _) = Arrange(
            switched: false,
            arguments: "{\"goal\":\"保留接口契约\",\"preserve\":[\"PIN-9\"]}");
        string? summaryPrompt = null;
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string prompt, CancellationToken _) => summaryPrompt = prompt)
            .ReturnsAsync("<summary>legacy fallback</summary>");

        var (result, _) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        summaryPrompt.Should().NotBeNull();
        summaryPrompt.Should().Contain("保留接口契约").And.Contain("必须保留: PIN-9");
    }

    [Fact]
    public async Task Execute_InvalidStructuredProposal_RejectsWithoutCallingCompaction() {
        JccCompactionRuntime.SetStrategy(CompactionStrategy.MapReduce);
        var (command, context, chat, composable, _) = Arrange(switched: true, arguments: "{\"strategy\":\"bogus\"}");

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(() => command.ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        output.Should().Contain("压缩提案参数无效").And.Contain("strategy");
        output.Should().NotContain("正在压缩上下文...");
        composable.Verify(c => c.ExecuteAsync(It.IsAny<ComposableCompactionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        chat.Verify(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static (
        CompactCommand Command,
        ChatCommandContext Context,
        Mock<IChatService> Chat,
        Mock<IComposableCompactionService> Composable,
        List<ComposableCompactionRequest> Captured) Arrange(bool switched, string arguments = "") {
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new ApiMessageRecord { Role = "user", Content = new string('a', 40) },
                new ApiMessageRecord { Role = "assistant", Content = new string('b', 80) },
                new ApiMessageRecord { Role = "user", Content = new string('c', 40) },
            ]);
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("<summary>legacy fallback</summary>");

        var contextManager = new Mock<IChatContextManager>();
        contextManager.Setup(c => c.GetCanonicalMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessageList.FromList([new ApiMessage(MessageRole.User, "CANONICAL-RAW")]));
        contextManager.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessageList.FromList([new ApiMessage(MessageRole.User, "REQUEST-VIEW-NOT-USED")]));

        var captured = new List<ComposableCompactionRequest>();
        var composable = new Mock<IComposableCompactionService>();
        composable.Setup(c => c.ExecuteAsync(It.IsAny<ComposableCompactionRequest>(), It.IsAny<CancellationToken>()))
            .Callback((ComposableCompactionRequest request, CancellationToken _) => captured.Add(request))
            .ReturnsAsync(new PersistedCompactionResult {
                PlanId = PlanId.From("map-reduce"),
                Succeeded = true,
                Changed = switched,
                State = new PersistedCompactionState {
                    WindowSwitched = switched,
                    RootMapId = switched ? RootMapId.From("map-root-1") : null,
                    MessagesRemoved = switched ? 3 : 0,
                    MessagesPreserved = switched ? 1 : 0,
                    PostCompactTokens = switched ? 20 : 0,
                },
                Trace = switched
                    ? [new CompactionStageTraceEntry { StageId = StageId.From("chunk-map-reduce"), Status = CompactionStageStatus.Applied }]
                    : [],
            });

        var services = new ServiceCollection();
        services.AddSingleton(contextManager.Object);
        services.AddSingleton(composable.Object);
        var commandServices = new CommandServices {
            ChatService = chat.Object,
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = services.BuildServiceProvider(),
        };
        var context = new ChatCommandContext {
            Arguments = arguments,
            SessionId = SessionId.From("test-session"),
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(commandServices),
        };
        return (new CompactCommand(), context, chat, composable, captured);
    }
}
