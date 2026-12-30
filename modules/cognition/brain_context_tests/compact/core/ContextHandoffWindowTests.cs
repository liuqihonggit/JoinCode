namespace Core.Context.Compact;

/// <summary>
/// 上下文交接 P2 关键点（DSG082）：窗口切换计划（tool-call 组不拆）、档案索引、正式切窗/失败回退、中间件结果。
/// </summary>
[Collection("EnvFlags")]
public sealed class ContextHandoffWindowTests {
    private const string ValidDocument = """
        ## 1. 当前目标
        完成上下文交接切窗。
        ## 2. 已完成项
        档案与窗口切换已接入。
        ## 3. 关键决策与理由
        先存档再切窗，失败回退 Legacy。
        ## 4. 失败/否决方案
        否决直接截断最近消息。
        ## 5. 工作集（改动文件/命令/结果）
        文件 ContextHandoffWindowSwitcher.cs；命令 dotnet test；结果通过。
        ## 6. 风险与注意事项
        tool-call 组不能拆开。
        ## 7. 待验证项
        档案检索工具召回质量。
        ## 8. 下一步
        放量实验。
        """;

    [Fact]
    public async Task WindowSwitcher_ToolCallGroupIsNotSplit() {
        var options = TestOptions(recentMessages: 2);
        await using var sut = CreateSwitcher(options);
        var history = BuildHistory();

        var plan = sut.BuildPlan(history, ValidDocument);

        plan.PreservedMessages.Should().HaveCount(4, "结尾两条消息 + 工具调用组整组保留");
        plan.PreservedMessages.Select(static m => m.Role).Should().Equal(
            MessageRole.Assistant, MessageRole.Tool, MessageRole.Tool, MessageRole.Assistant);
        plan.ArchivedMessages.Should().HaveCount(3);
        plan.ArchivedMessages.Should().NotContain(static m => m.Role == MessageRole.System);
        plan.PostCompactTokens.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task HandoffService_SwitchesWindow_ArchivesAndRecordsLedger() {
        using var env = HandoffEnv("1", "0", "1");
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ValidDocument);
        IReadOnlyList<ApiMessage>? preserved = null;
        chat.Setup(c => c.SwitchHandoffWindowAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()))
            .Callback<string, IReadOnlyList<ApiMessage>, CancellationToken>((_, messages, _) => preserved = messages)
            .Returns(Task.CompletedTask);
        var archive = new Mock<IContextArchiveService>();
        archive.Setup(a => a.SaveFoldArchiveAsync(It.IsAny<SessionId>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(FoldId.From("fold-p2-001"));
        var fs = CreateFileSystem();
        var options = TestOptions(recentMessages: 2);
        await using var switcher = CreateSwitcher(options);
        await using var indexer = new ContextHandoffArchiveIndexer(archive.Object);
        await using var sut = new ContextHandoffService(
            CreateWriter(chat.Object, options), fs, options, switcher, indexer, chat.Object);

        var outcome = await sut.ExecuteAsync(CreateRequest(BuildHistory()));

        outcome.WindowSwitched.Should().BeTrue();
        outcome.FallbackToLegacy.Should().BeFalse();
        outcome.State.Should().Be(ContextHandoffState.ActiveWithArchive);
        outcome.ArchiveId.Should().Be(ArchiveId.From("fold-p2-001"));
        outcome.MessagesRemoved.Should().Be(3);
        outcome.MessagesPreserved.Should().Be(4);
        outcome.CheckpointDocument.Should().Be(ValidDocument);
        preserved.Should().HaveCount(4);
        archive.Verify(a => a.SaveFoldArchiveAsync(
            It.Is<SessionId>(s => s.Value == "default"), It.IsAny<IReadOnlyList<ApiMessage>>(),
            ValidDocument, It.IsAny<CancellationToken>()), Times.Once);
        var ledger = fs.ReadAllText("/test/project/.xxx/logs/context-handoff/ledger.jsonl");
        ledger.Should().Contain("\"arm\":\"B\"");
        ledger.Should().Contain("\"mode\":\"handoff\"");
        ledger.Should().Contain("\"switchResult\":\"window_switched\"");
        ledger.Should().Contain("\"archiveId\":\"fold-p2-001\"");
    }

    [Fact]
    public async Task HandoffService_NoArchiveArm_EndsActiveNoArchive() {
        using var env = HandoffEnv("1", "0", "0");
        var chat = CreateChatWithDoc();
        var archive = CreateArchive("fold-d-001");
        var fs = CreateFileSystem();
        var options = TestOptions(recentMessages: 2);
        await using var switcher = CreateSwitcher(options);
        await using var indexer = new ContextHandoffArchiveIndexer(archive.Object);
        await using var sut = new ContextHandoffService(
            CreateWriter(chat.Object, options), fs, options, switcher, indexer, chat.Object);

        var outcome = await sut.ExecuteAsync(CreateRequest(BuildHistory()));

        outcome.WindowSwitched.Should().BeTrue();
        outcome.State.Should().Be(ContextHandoffState.ActiveNoArchive);
        var ledger = fs.ReadAllText("/test/project/.xxx/logs/context-handoff/ledger.jsonl");
        ledger.Should().Contain("\"arm\":\"D\"");
        ledger.Should().Contain("\"mode\":\"handoff_no_archive\"");
    }

    [Fact]
    public async Task HandoffService_ArchiveFails_FallsBackWithoutSwitching() {
        using var env = HandoffEnv("1", "0", "1");
        var chat = CreateChatWithDoc();
        var archive = new Mock<IContextArchiveService>();
        archive.Setup(a => a.SaveFoldArchiveAsync(It.IsAny<SessionId>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(FoldId.Empty);
        var fs = CreateFileSystem();
        var options = TestOptions(recentMessages: 2);
        await using var switcher = CreateSwitcher(options);
        await using var indexer = new ContextHandoffArchiveIndexer(archive.Object);
        await using var sut = new ContextHandoffService(
            CreateWriter(chat.Object, options), fs, options, switcher, indexer, chat.Object);

        var outcome = await sut.ExecuteAsync(CreateRequest(BuildHistory()));

        outcome.WindowSwitched.Should().BeFalse();
        outcome.FallbackToLegacy.Should().BeTrue();
        outcome.State.Should().Be(ContextHandoffState.LegacyCompacted);
        outcome.FallbackReason.Should().Be("archive_failed");
        chat.Verify(c => c.SwitchHandoffWindowAsync(
            It.IsAny<string>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()), Times.Never);
        fs.ReadAllText("/test/project/.xxx/logs/context-handoff/ledger.jsonl")
            .Should().Contain("\"switchResult\":\"fallback_legacy\"");
    }

    [Fact]
    public async Task Middleware_WindowSwitched_ProducesHandoffCompactResult() {
        var service = new Mock<IContextHandoffService>();
        service.SetupGet(s => s.Mode).Returns(ContextHandoffMode.Handoff);
        service.Setup(s => s.ExecuteAsync(It.IsAny<ContextHandoffRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContextHandoffOutcome {
                State = ContextHandoffState.ActiveWithArchive,
                WindowSwitched = true,
                HandoffId = HandoffId.From("h-001"),
                ArchiveId = ArchiveId.From("fold-p2-001"),
                CheckpointTokens = 42,
                CheckpointDocument = ValidDocument,
                PostCompactTokens = 120,
                MessagesRemoved = 3,
                MessagesPreserved = 4,
            });
        await using var sut = new ContextHandoffMiddleware(service.Object);
        var context = new CompactContext {
            Request = new CompactRequest { Messages = BuildHistory(), Trigger = CompactTrigger.Auto, SessionId = SessionId.From("s-1") },
            PreCompactTokens = 160_000,
        };
        var nextCalled = false;

        await sut.InvokeAsync(context, (_, _) => { nextCalled = true; return Task.CompletedTask; }, CancellationToken.None);

        nextCalled.Should().BeFalse();
        context.Result.Should().NotBeNull();
        context.Result!.Level.Should().Be(CompactLevel.ContextHandoff);
        context.Result.Compacted.Should().BeTrue();
        context.Result.MessagesRemoved.Should().Be(3);
        context.Result.MessagesPreserved.Should().Be(4);
        context.Result.Metadata["handoffId"].GetString().Should().Be("h-001");
        context.Result.Metadata["archiveId"].GetString().Should().Be("fold-p2-001");
        context.Result.Metadata["checkpointTokens"].GetInt32().Should().Be(42);
    }

    private static EnvVarScope HandoffEnv(string enabled, string shadow, string history) {
        var flags = FeatureFlagCatalog.Default.Flags;
        return EnvVarScope.Set(flags["ContextHandoff"].Env, enabled)
            .Add(flags["ContextHandoffShadow"].Env, shadow)
            .Add(flags["ContextHandoffHistorySearch"].Env, history);
    }

    private static ContextHandoffOptions TestOptions(int recentMessages) => new() {
        TriggerPercent = 80,
        RecentMessagesToKeep = recentMessages,
        CheckpointMaxTokens = 2000,
        WriteTimeoutMs = 60000,
    };

    private static ContextHandoffWindowSwitcher CreateSwitcher(ContextHandoffOptions options) => new(
        new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance), options);

    private static ContextHandoffCheckpointWriter CreateWriter(IChatService chat, ContextHandoffOptions options) => new(
        chat,
        new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance),
        options);

    private static Mock<IChatService> CreateChatWithDoc() {
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ValidDocument);
        chat.Setup(c => c.SwitchHandoffWindowAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return chat;
    }

    private static Mock<IContextArchiveService> CreateArchive(string foldId) {
        var archive = new Mock<IContextArchiveService>();
        archive.Setup(a => a.SaveFoldArchiveAsync(It.IsAny<SessionId>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(FoldId.From(foldId));
        return archive;
    }

    private static ContextHandoffRequest CreateRequest(IReadOnlyList<ApiMessage> history) => new() {
        SessionId = SessionId.From("test-session"),
        TriggerTokens = 160_000,
        ContextWindowTokens = 200_000,
        Messages = history,
    };

    private static IReadOnlyList<ApiMessage> BuildHistory() {
        var toolCallMetadata = new Dictionary<string, System.Text.Json.JsonElement> {
            ["toolCalls"] = System.Text.Json.JsonSerializer.SerializeToElement(new[] {
                new { Id = "call-1", Name = "grep", Arguments = "{}" },
            }),
        };
        return [
            new ApiMessage(MessageRole.System, "static system prefix"),
            new ApiMessage(MessageRole.User, "u1"),
            new ApiMessage(MessageRole.Assistant, "a1"),
            new ApiMessage(MessageRole.User, "u2"),
            new ApiMessage(MessageRole.Assistant, "call grep", toolCallMetadata),
            new ApiMessage(MessageRole.Tool, "t1"),
            new ApiMessage(MessageRole.Tool, "t2"),
            new ApiMessage(MessageRole.Assistant, "a3"),
        ];
    }

    private static Testing.Common.Services.InMemoryFileSystem CreateFileSystem() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/project");
        return fs;
    }
}
