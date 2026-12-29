namespace Composition.Tests.Commands;

/// <summary>
/// /compact 在 Handoff 策略下的路由测试 — 手动压缩应走交接硬切窗口，而非单次摘要。
/// </summary>
[Collection("command-output")]
public sealed class CompactCommandCompactionModeTests {
    [Fact]
    public async Task Execute_HandoffStrategy_UsesHandoffWindowSwitchInsteadOfLegacySummary() {
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new ApiMessageRecord { Role = "user", Content = new string('a', 40) },
                new ApiMessageRecord { Role = "assistant", Content = new string('b', 80) },
                new ApiMessageRecord { Role = "user", Content = new string('c', 40) },
            ]);
        var contextManager = new Mock<IChatContextManager>();
        contextManager.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(MessageList.FromList([new ApiMessage(MessageRole.User, "history")]));

        var handoff = new Mock<Core.Context.Compact.IContextHandoffService>();
        handoff.SetupGet(h => h.Mode).Returns(JoinCode.Abstractions.Configuration.FeatureFlags.ContextHandoffMode.Handoff);
        handoff.Setup(h => h.ExecuteAsync(It.IsAny<Core.Context.Compact.ContextHandoffRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Core.Context.Compact.ContextHandoffOutcome {
                State = Core.Context.Compact.ContextHandoffState.ActiveWithArchive,
                WindowSwitched = true,
                MessagesRemoved = 3,
                MessagesPreserved = 1,
                PostCompactTokens = 25,
                CheckpointDocument = "handoff-doc",
            });

        var services = new ServiceCollection();
        services.AddSingleton(contextManager.Object);
        services.AddSingleton(handoff.Object);
        var commandServices = new CommandServices {
            ChatService = chat.Object,
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = services.BuildServiceProvider(),
        };
        var context = new ChatCommandContext {
            Arguments = "",
            SessionId = SessionId.From("test-session"),
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(commandServices),
        };

        var (result, output) = await CommandTestHarness.CaptureOutputAsync(
            () => new CompactCommand().ExecuteAsync(context));

        result.ShouldContinue.Should().BeTrue();
        handoff.Verify(h => h.ExecuteAsync(
            It.Is<Core.Context.Compact.ContextHandoffRequest>(r =>
                r.Trigger == Core.Context.Compact.CompactTrigger.Manual && r.Messages.Count == 1),
            It.IsAny<CancellationToken>()), Times.Once);
        chat.Verify(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "Handoff 正式切窗成功后不应再走单次摘要");
        chat.Verify(c => c.CompactHistoryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        output.Should().Contain("上下文已压缩");
    }
}
