namespace Core.Context.Compact;

/// <summary>
/// DSG084 MapReduce 上下文折叠关键点：tool-call 组不拆、分块 map→reduce→索引落盘→切窗指针、
/// 影子/消融/失败回退、会话隔离索引与检索。
/// </summary>
[Collection("EnvFlags")]
public sealed class ContextMapFoldTests {
    private const string MapSummary = """
        【摘要】
        第一轮口令 ALPHA 已记录。
        【关键事实】
        口令 ALPHA-7f3a 保存在原始消息中。
        【文件与命令】
        ContextMapFoldService.cs。
        【错误与修复】
        无。
        【未决问题】
        验证按 map id 读回原文。
        """;

    private const string ValidHandoff = """
        ## 1. 当前目标
        验证 MapReduce 上下文折叠。
        ## 2. 已完成项
        分块 map 与索引已生成。
        ## 3. 关键决策与理由
        先写节点再写索引。
        ## 4. 失败/否决方案
        否决单次全量摘要。
        ## 5. 工作集（改动文件/命令/结果）
        文件 ContextMapFoldService.cs；命令 dotnet test；结果通过。
        ## 6. 风险与注意事项
        指针必须注入。
        ## 7. 待验证项
        recall_map 检索命中率。
        ## 8. 下一步
        落 recall_map 工具。
        """;

    [Fact]
    public void Partitioner_DoesNotSplitAssistantToolGroup_EvenWhenOversized() {
        var micro = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var sut = new SessionChunkPartitioner(micro);
        var messages = new List<ApiMessage> {
            new(MessageRole.User, new string('a', 400)),
            new(MessageRole.Assistant, new string('b', 400)),
            new(MessageRole.Tool, new string('c', 400)),
            new(MessageRole.User, new string('d', 400)),
        };

        var chunks = sut.Partition(messages, tokenBudget: 10);

        chunks.Should().HaveCount(3);
        chunks[1].StartMessageIndex.Should().Be(1);
        chunks[1].EndMessageIndex.Should().Be(3);
        chunks[1].Messages.Select(m => m.Role).Should().Equal(MessageRole.Assistant, MessageRole.Tool);
        chunks[1].OversizedSingleGroup.Should().BeTrue();
    }

    [Fact]
    public async Task Execute_ActiveArm_SwitchesWindowWithPointerAndSessionScopedIndex() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["ContextMapFold"].Env, "1")
            .Add(flags["ContextMapFoldShadow"].Env, "0")
            .Add(flags["ContextMapRetrieval"].Env, "1");
        var chat = new Mock<IChatService>();
        string? capturedDoc = null;
        string? capturedPointer = null;
        chat.Setup(c => c.SwitchMapFoldWindowAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()))
            .Callback((string doc, string? pointer, IReadOnlyList<ApiMessage> _, CancellationToken _) => { capturedDoc = doc; capturedPointer = pointer; })
            .Returns(Task.CompletedTask);
        var store = new Mock<IContextMapIndexStore>();
        ContextMapNode? savedRoot = null;
        IReadOnlyList<ContextMapNode>? savedNodes = null;
        SessionId? savedSession = null;
        store.Setup(s => s.SaveSessionIndexAsync(It.IsAny<SessionId>(), It.IsAny<ContextMapNode>(), It.IsAny<IReadOnlyList<ContextMapNode>>(), It.IsAny<CancellationToken>()))
            .Callback((SessionId sid, ContextMapNode root, IReadOnlyList<ContextMapNode> nodes, CancellationToken _) => { savedSession = sid; savedRoot = root; savedNodes = nodes; })
            .Returns(Task.CompletedTask);
        var fs = CreateFileSystem();
        await using var sut = CreateService(chat.Object, store.Object, fs);

        var outcome = await sut.ExecuteAsync(CreateRequest(SessionId.From("session-alpha")));

        outcome.WindowSwitched.Should().BeTrue();
        outcome.RootMapId.Value.Should().StartWith("map-root-");
        outcome.ChunkCount.Should().BeGreaterThanOrEqualTo(2);
        capturedPointer.Should().Contain("[context-map: root=");
        capturedPointer.Should().Contain("recall_map");
        capturedDoc.Should().Contain("## 1. 当前目标");
        savedSession.Should().Be(SessionId.From("session-alpha"));
        ArgumentNullException.ThrowIfNull(savedRoot);
        ArgumentNullException.ThrowIfNull(savedNodes);
        savedNodes.Should().HaveCount(outcome.ChunkCount);
        savedRoot.ChildIds.Should().HaveCount(outcome.ChunkCount);
        savedNodes.SelectMany(n => n.Messages).Should().Contain(m => m.Content.Contains("ALPHA", StringComparison.Ordinal));
        savedNodes.All(n => n.SessionId.Value == "session-alpha").Should().BeTrue();
        fs.ReadAllText("/test/project/.xxx/logs/context-map/ledger.jsonl").Should().Contain("\"state\":\"window_switched\"");
    }

    [Fact]
    public async Task Execute_ShadowMode_WritesIndexButDoesNotSwitchWindow() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["ContextMapFold"].Env, "1")
            .Add(flags["ContextMapFoldShadow"].Env, "1");
        var chat = new Mock<IChatService>();
        var store = new Mock<IContextMapIndexStore>();
        store.Setup(s => s.SaveSessionIndexAsync(It.IsAny<SessionId>(), It.IsAny<ContextMapNode>(), It.IsAny<IReadOnlyList<ContextMapNode>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var fs = CreateFileSystem();
        await using var sut = CreateService(chat.Object, store.Object, fs);

        var outcome = await sut.ExecuteAsync(CreateRequest(SessionId.From("session-shadow")));

        outcome.ShadowRecorded.Should().BeTrue();
        outcome.WindowSwitched.Should().BeFalse();
        store.Verify(s => s.SaveSessionIndexAsync(It.IsAny<SessionId>(), It.IsAny<ContextMapNode>(), It.IsAny<IReadOnlyList<ContextMapNode>>(), It.IsAny<CancellationToken>()), Times.Once);
        chat.Verify(c => c.SwitchMapFoldWindowAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()), Times.Never);
        fs.ReadAllText("/test/project/.xxx/logs/context-map/ledger.jsonl").Should().Contain("\"state\":\"shadow_recorded\"");
    }

    [Fact]
    public async Task Execute_RetrievalOff_OmitsPointer() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["ContextMapFold"].Env, "1")
            .Add(flags["ContextMapFoldShadow"].Env, "0")
            .Add(flags["ContextMapRetrieval"].Env, "0");
        var chat = new Mock<IChatService>();
        var capturedPointer = (string?)"unset";
        chat.Setup(c => c.SwitchMapFoldWindowAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()))
            .Callback((string _, string? pointer, IReadOnlyList<ApiMessage> _, CancellationToken _) => capturedPointer = pointer)
            .Returns(Task.CompletedTask);
        var store = new Mock<IContextMapIndexStore>();
        store.Setup(s => s.SaveSessionIndexAsync(It.IsAny<SessionId>(), It.IsAny<ContextMapNode>(), It.IsAny<IReadOnlyList<ContextMapNode>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        await using var sut = CreateService(chat.Object, store.Object, CreateFileSystem());

        var outcome = await sut.ExecuteAsync(CreateRequest(SessionId.From("session-ablation")));

        outcome.WindowSwitched.Should().BeTrue();
        capturedPointer.Should().BeNull();
    }

    [Fact]
    public async Task Execute_InvalidReduce_FallsBackLegacyWithoutSwitch() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["ContextMapFold"].Env, "1")
            .Add(flags["ContextMapFoldShadow"].Env, "0")
            .Add(flags["ContextMapRetrieval"].Env, "1");
        var chat = new Mock<IChatService>();
        var store = new Mock<IContextMapIndexStore>();
        var fs = CreateFileSystem();
        await using var sut = CreateService(chat.Object, store.Object, fs, reduceDocument: "只有一段普通摘要");

        var outcome = await sut.ExecuteAsync(CreateRequest(SessionId.From("session-fail")));

        outcome.WindowSwitched.Should().BeFalse();
        outcome.FallbackReason.Should().Contain("reduce_incomplete_fields");
        chat.Verify(c => c.SwitchMapFoldWindowAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()), Times.Never);
        store.Verify(s => s.SaveSessionIndexAsync(It.IsAny<SessionId>(), It.IsAny<ContextMapNode>(), It.IsAny<IReadOnlyList<ContextMapNode>>(), It.IsAny<CancellationToken>()), Times.Never);
        fs.ReadAllText("/test/project/.xxx/logs/context-map/ledger.jsonl").Should().Contain("\"state\":\"fallback_legacy\"");
    }

    [Fact]
    public async Task FileIndexStore_IsSessionScoped_AndSupportsSearchAndGlobalSessions() {
        var fs = CreateFileSystem();
        await using var store = new FileContextMapIndexStore(fs, baseDirectory: "/appdata/notebook");
        var root = new ContextMapNode { NodeId = ContextNodeId.From("map-root-a"), SessionId = SessionId.From("sess-a"), Kind = "root", RangeEnd = 2, ChildIds = [ContextNodeId.From("map-00-a")], Summary = new ContextMapSummary { Brief = "root a" } };
        var child = new ContextMapNode { NodeId = ContextNodeId.From("map-00-a"), SessionId = SessionId.From("sess-a"), ParentId = ContextNodeId.From("map-root-a"), Kind = "map", Messages = [new ContextMapMessageRecord { Role = "user", Content = "SECRET-XX001" }], Summary = new ContextMapSummary { Brief = "chunk", KeyFacts = "XX001" } };

        await store.SaveSessionIndexAsync(SessionId.From("sess-a"), root, [child]);
        await Task.Delay(5);
        await store.SaveSessionIndexAsync(SessionId.From("sess-b"),
            new ContextMapNode { NodeId = ContextNodeId.From("map-root-b"), SessionId = SessionId.From("sess-b"), Kind = "root", Summary = new ContextMapSummary { Brief = "root b" } }, []);

        var indexA = await store.GetSessionIndexAsync(SessionId.From("sess-a"));
        indexA.Should().NotBeNull();
        ArgumentNullException.ThrowIfNull(indexA);
        indexA.RootMapId.Value.Should().Be("map-root-a");
        indexA.Nodes.Should().Contain(n => n.NodeId.Value == "map-00-a");
        var node = await store.GetNodeAsync(SessionId.From("sess-a"), ContextNodeId.From("map-00-a"));
        node.Should().NotBeNull();
        ArgumentNullException.ThrowIfNull(node);
        node.Messages.Should().ContainSingle(m => m.Content.Contains("SECRET-XX001", StringComparison.Ordinal));
        (await store.SearchAsync(SessionId.From("sess-a"), "XX001", 5)).Should().ContainSingle(e => e.NodeId.Value == "map-00-a");
        (await store.SearchAsync(SessionId.From("sess-a"), "root b", 5)).Should().BeEmpty();
        var sessions = await store.ListSessionsAsync();
        sessions.Select(s => s.SessionId.Value).Should().Equal("sess-b", "sess-a");
    }

    [Fact]
    public async Task Execute_WithProposal_AppendsGuidanceToMapAndReducePrompts() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["ContextMapFold"].Env, "1")
            .Add(flags["ContextMapFoldShadow"].Env, "0")
            .Add(flags["ContextMapRetrieval"].Env, "1");
        var chat = new Mock<IChatService>();
        chat.Setup(c => c.SwitchMapFoldWindowAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IReadOnlyList<ApiMessage>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var store = new Mock<IContextMapIndexStore>();
        store.Setup(s => s.SaveSessionIndexAsync(It.IsAny<SessionId>(), It.IsAny<ContextMapNode>(), It.IsAny<IReadOnlyList<ContextMapNode>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var prompts = new List<string>();
        await using var sut = CreateService(chat.Object, store.Object, CreateFileSystem(), onPrompt: prompts.Add);
        var proposal = new CompactionProposal {
            Goal = "保留接口契约",
            Focus = ["认证"],
            Preserve = ["PIN-9"],
        };

        var outcome = await sut.ExecuteAsync(CreateRequest(SessionId.From("session-guidance"), proposal));

        outcome.WindowSwitched.Should().BeTrue();
        prompts.Should().NotBeEmpty().And.OnlyContain(prompt =>
            prompt.Contains("保留接口契约", StringComparison.Ordinal)
            && prompt.Contains("认证", StringComparison.Ordinal)
            && prompt.Contains("PIN-9", StringComparison.Ordinal));
    }

    private static ContextMapFoldService CreateService(
        IChatService chat,
        IContextMapIndexStore store,
        Testing.Common.Services.InMemoryFileSystem fs,
        string reduceDocument = ValidHandoff,
        Action<string>? onPrompt = null) {
        var query = new Mock<IQueryService>();
        query.Setup(q => q.GetApiMessageContentsAsync(It.IsAny<MessageList>(), It.IsAny<ChatOptions?>(), It.IsAny<IChatClient?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((MessageList history, ChatOptions? _, IChatClient? _, CancellationToken _) => {
                var prompt = history.LastOrDefault(m => m.Role == MessageRole.User)?.Content ?? string.Empty;
                onPrompt?.Invoke(prompt);
                if (prompt.Contains("CTX_MAP_CHUNK", StringComparison.Ordinal))
                    return [new ApiMessage(MessageRole.Assistant, MapSummary)];
                if (prompt.Contains("CTX_MAP_REDUCE", StringComparison.Ordinal))
                    return [new ApiMessage(MessageRole.Assistant, reduceDocument)];
                return [new ApiMessage(MessageRole.Assistant, "ok")];
            });
        var kernel = new Mock<IChatClient>();
        kernel.Setup(k => k.GetChatCompletionService()).Returns(query.Object);
        var micro = new MicrocompactService(JoinCode.Abstractions.Clock.SystemClockService.Instance);
        var switcher = new ContextHandoffWindowSwitcher(micro, new ContextHandoffOptions {
            TriggerPercent = 80,
            RecentMessagesToKeep = 1,
            CheckpointMaxTokens = 2000,
            WriteTimeoutMs = 60000,
        });
        return new ContextMapFoldService(
            micro,
            kernel.Object,
            store,
            chat,
            fs,
            new ContextMapFoldOptions {
                ChunkTokenBudget = 30,
                MapSummaryMaxTokens = 800,
                ReduceMaxTokens = 2000,
                WriteTimeoutMs = 60000,
                RetrievalMaxTokens = 4000,
            },
            switcher);
    }

    private static ContextMapFoldRequest CreateRequest(SessionId sessionId, CompactionProposal? proposal = null) => new() {
        SessionId = sessionId,
        TriggerTokens = 170_000,
        ContextWindowTokens = 200_000,
        Trigger = CompactTrigger.Auto,
        Proposal = proposal,
        Messages = [
            new ApiMessage(MessageRole.User, "ALPHA " + new string('a', 200)),
            new ApiMessage(MessageRole.Assistant, "assistant " + new string('b', 200)),
            new ApiMessage(MessageRole.User, "second " + new string('c', 200)),
            new ApiMessage(MessageRole.Assistant, "assistant2 " + new string('d', 200)),
            new ApiMessage(MessageRole.User, "recent message"),
        ],
    };

    private static Testing.Common.Services.InMemoryFileSystem CreateFileSystem() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/project");
        return fs;
    }
}
