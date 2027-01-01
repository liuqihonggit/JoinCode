namespace JoinCode.Host.Tests.Adapters;

/// <summary>
/// mainAgent 路径消息持久化回归 — 真实消息循环暴露的 P0/P1/P2：
/// 1) 工具轮次（assistant tool_call / tool result）必须回写上下文管理器（P0）；
/// 2) transcript 差量必须包含工具轮次（P1）；
/// 3) 回合中插入动态 System 消息后，差量不得重复落盘上一轮 assistant（P2）。
/// </summary>
public sealed class SessionControllerMainAgentPersistenceTests {
    /// <summary>
    /// 端到端：mainAgent 执行一轮含工具调用的查询后，
    /// 上下文管理器应收到 assistant(tool_call)/tool(result)/assistant(final) 各一次，
    /// transcript 差量应含工具轮次且最终 assistant 不重复。
    /// </summary>
    [Fact]
    public async Task MainAgentPath_PersistsToolTurns_AndTranscriptDeltaSkipsDynamicSystem() {
        var contextManager = new Mock<IChatContextManager>();
        contextManager.SetupGet(c => c.SessionId).Returns(SessionId.From("test-session"));

        // 回合开始快照：仅系统消息（startCount 排除 System 后为 0）
        var startHistory = new MessageList();
        startHistory.AddSystemMessage("system prompt");

        // 回合结束快照：动态 System 插在对话前（模拟回合中注入的提醒），对话含完整工具轮次
        var endHistory = CreateEndHistoryWithToolTurns();

        // 调用序列：1=回合开始 startSnapshot，2=PreProcess 读系统提示词，3=AgentBase 取初始历史，4=PostProcess 取差量快照
        contextManager.SetupSequence(c => c.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(startHistory)
            .ReturnsAsync(startHistory)
            .ReturnsAsync(startHistory)
            .ReturnsAsync(endHistory);

        var transcript = new Mock<ITranscriptService>();
        transcript.Setup(t => t.AppendEntriesAsync(
                It.IsAny<SessionId>(), It.IsAny<IReadOnlyList<TranscriptEntry>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var services = new ServiceCollection();
        services.AddSingleton(contextManager.Object);
        services.AddSingleton(transcript.Object);
        var sp = services.BuildServiceProvider();

        var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: CreateQueryEngineThatSimulatesToolTurns(), logger: null, contextManager: contextManager.Object);
        var controller = new SessionController(
            new Mock<IChatService>().Object,
            new Mock<IEventConsumer>().Object,
            new TurnDiffService(),
            SessionId.From("test-session"),
            sp,
            mainAgent: agent);

        var result = await controller.StreamResponseAsync("读取 README", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded, result.ErrorMessage);
        VerifyPersistedToolTurns(contextManager, transcript);
    }

    private static MessageList CreateEndHistoryWithToolTurns() {
        var endHistory = new MessageList();
        endHistory.AddSystemMessage("system prompt");
        endHistory.AddSystemMessage("dynamic reminder 1");
        endHistory.AddSystemMessage("dynamic reminder 2");
        endHistory.AddUserMessage("读取 README");
        endHistory.Add(new ApiMessage(MessageRole.Assistant, null, ToolCallEntry.BuildAssistantMetadata([
            new ToolCallEntry { Id = "call-1", Name = "read", Arguments = "{}" }
        ])));
        endHistory.Add(new ApiMessage(MessageRole.Tool, "tool result", ToolCallEntry.BuildToolResultMetadata(ToolCallId.From("call-1"), "read")));
        endHistory.AddAssistantMessage("final answer");
        return endHistory;
    }

    private static void VerifyPersistedToolTurns(Mock<IChatContextManager> contextManager, Mock<ITranscriptService> transcript) {
        // P0：工具轮次必须回写上下文管理器
        contextManager.Verify(c => c.AddAssistantToolCallMessageAsync(
            null, It.IsAny<IReadOnlyDictionary<string, JsonElement>>(), It.IsAny<CancellationToken>()), Times.Once);
        contextManager.Verify(c => c.AddToolResultMessageAsync(
            "tool result", It.IsAny<IReadOnlyDictionary<string, JsonElement>>(),
            It.IsAny<IReadOnlyList<ToolContent>?>(), It.IsAny<CancellationToken>()), Times.Once);
        // P0/P2：最终 assistant 只回写一次
        contextManager.Verify(c => c.AddAssistantMessageAsync("final answer", It.IsAny<CancellationToken>()), Times.Once);

        // P1/P2：transcript 差量含工具轮次，且最终 assistant 不重复
        transcript.Verify(t => t.AppendEntriesAsync(
            SessionId.From("test-session"),
            It.Is<IReadOnlyList<TranscriptEntry>>(entries =>
                entries.Any(e => e.Role == "assistant" && e.Content == "(tool call)") &&
                entries.Any(e => e.Role == "tool" && e.Content == "tool result") &&
                entries.Count(e => e.Role == "assistant" && e.Content == "final answer") == 1),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// P0 记账回归（TASK189）：主代理路径绕过 ProcessUsageMiddleware，Completion 的 usage 必须落 CostTracker；
    /// Done 缺 ModelId 时用运行态模型兜底（部分供应商流式 chunk 不带 model）。
    /// </summary>
    [Fact]
    public async Task MainAgentPath_CompleteUsage_RecordsCostWithSessionAndFallbackModel() {
        var contextManager = new Mock<IChatContextManager>();
        contextManager.SetupGet(c => c.SessionId).Returns(SessionId.From("test-session"));

        var history = new MessageList();
        history.AddSystemMessage("system prompt");
        contextManager.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(history);

        var transcript = new Mock<ITranscriptService>();
        transcript.Setup(t => t.AppendEntriesAsync(
                It.IsAny<SessionId>(), It.IsAny<IReadOnlyList<TranscriptEntry>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var costTracker = new Mock<ICostTracker>();
        var fastMode = new Mock<IFastModeService>();
        fastMode.SetupGet(f => f.PrimaryModelId).Returns("gpt-4o");
        fastMode.SetupGet(f => f.IsFastModeActive).Returns(false);

        var services = new ServiceCollection();
        services.AddSingleton(contextManager.Object);
        services.AddSingleton(transcript.Object);
        services.AddSingleton(costTracker.Object);
        services.AddSingleton(fastMode.Object);
        var sp = services.BuildServiceProvider();

        var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: CreateQueryEngineWithUsage(), logger: null, contextManager: contextManager.Object);
        var controller = new SessionController(
            new Mock<IChatService>().Object,
            new Mock<IEventConsumer>().Object,
            new TurnDiffService(),
            SessionId.From("test-session"),
            sp,
            mainAgent: agent);

        var result = await controller.StreamResponseAsync("hi", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded, result.ErrorMessage);
        costTracker.Verify(c => c.RecordUsage("gpt-4o", 100, 20, 0, 0, 1234, SessionId.From("test-session")), Times.Once,
            "主代理 Completion 用量必须按会话记账，ModelId 缺失应回退运行态主模型，且要带上本回合 API 耗时");
    }

    /// <summary>mock QueryEngine — 输出带 usage 的 Complete（ModelId 缺省，复刻不带 model 的供应商流）。</summary>
    private static IQueryEngine CreateQueryEngineWithUsage() {
        var mock = new Mock<IQueryEngine>();
        mock.Setup(e => e.QueryAsync(It.IsAny<string>(), It.IsAny<MessageList>(), It.IsAny<QueryOptions?>(), It.IsAny<CancellationToken>()))
            .Returns((string input, MessageList history, QueryOptions? _, CancellationToken ct) => SimulateUsageTurnAsync(input, history, ct));
        return mock.Object;
    }

    private static async IAsyncEnumerable<QueryStreamChunk> SimulateUsageTurnAsync(
        string input,
        MessageList history,
        [EnumeratorCancellation] CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        history.AddUserMessage(input);
        history.AddAssistantMessage("final answer");
        yield return new QueryStreamChunk { Type = AgentStreamChunkType.Content, Content = "final answer" };
        yield return new QueryStreamChunk {
            Type = AgentStreamChunkType.Complete,
            Content = "final answer",
            Usage = new TokenUsage(100, 20),
            ExecutionTimeMs = 1234
        };
    }

    /// <summary>mock QueryEngine — 模拟真实 QueryEngine 向传入历史写入当前用户消息与完整工具轮次。</summary>
    private static IQueryEngine CreateQueryEngineThatSimulatesToolTurns() {
        var mock = new Mock<IQueryEngine>();
        mock.Setup(e => e.QueryAsync(It.IsAny<string>(), It.IsAny<MessageList>(), It.IsAny<CancellationToken>()))
            .Returns((string input, MessageList history, CancellationToken ct) => SimulateToolTurnAsync(input, history, ct));
        mock.Setup(e => e.QueryAsync(It.IsAny<string>(), It.IsAny<MessageList>(), It.IsAny<QueryOptions?>(), It.IsAny<CancellationToken>()))
            .Returns((string input, MessageList history, QueryOptions? _, CancellationToken ct) => SimulateToolTurnAsync(input, history, ct));
        return mock.Object;
    }

    /// <summary>
    /// ADR 0198 不落库：主代理步首注入的后台摘要只进本轮查询历史，
    /// 不得随回合增量写回上下文管理器/transcript。
    /// </summary>
    [Fact]
    public async Task MainAgentPath_DoesNotPersist_BackgroundDigest() {
        var contextManager = new Mock<IChatContextManager>();
        contextManager.SetupGet(c => c.SessionId).Returns(SessionId.From("test-session"));

        var history = new MessageList();
        history.AddSystemMessage("system prompt");
        contextManager.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(history);

        var transcript = new Mock<ITranscriptService>();
        transcript.Setup(t => t.AppendEntriesAsync(
                It.IsAny<SessionId>(), It.IsAny<IReadOnlyList<TranscriptEntry>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var digest = new Mock<IBackgroundStatusDigest>();
        digest.Setup(d => d.BuildDigestAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync($"{IBackgroundStatusDigest.MessageOpenTag}\n后台还有 1 项在跑\n</background-status>");

        var services = new ServiceCollection();
        services.AddSingleton(contextManager.Object);
        services.AddSingleton(transcript.Object);
        services.AddSingleton(digest.Object);
        var sp = services.BuildServiceProvider();

        var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: CreateQueryEngineThatSimulatesToolTurnsWithInjection(), logger: null, contextManager: contextManager.Object);
        var controller = new SessionController(
            new Mock<IChatService>().Object,
            new Mock<IEventConsumer>().Object,
            new TurnDiffService(),
            SessionId.From("test-session"),
            sp,
            mainAgent: agent);

        var result = await controller.StreamResponseAsync("读取 README", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded, result.ErrorMessage);
        // 注入真实发生（非空跑）：摘要构建被调用且进了本轮历史
        digest.Verify(d => d.BuildDigestAsync(It.IsAny<CancellationToken>()), Times.Once);
        history.Should().Contain(m => m.Content != null && m.Content.Contains("<background-status>"));
        // 但持久化增量必须过滤它；工具轮次与最终回答照常落库
        contextManager.Verify(c => c.AddUserMessageAsync(
            It.Is<string>(text => text.Contains("<background-status>")), It.IsAny<MessageOriginKind?>(), It.IsAny<CancellationToken>()), Times.Never);
        contextManager.Verify(c => c.AddAssistantToolCallMessageAsync(
            null, It.IsAny<IReadOnlyDictionary<string, JsonElement>>(), It.IsAny<CancellationToken>()), Times.Once);
        contextManager.Verify(c => c.AddAssistantMessageAsync("final answer", It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>mock QueryEngine — 首个迭代起点回调 OnIterationStart（复刻真实引擎的步首注入时机）。</summary>
    private static IQueryEngine CreateQueryEngineThatSimulatesToolTurnsWithInjection() {
        var mock = new Mock<IQueryEngine>();
        mock.Setup(e => e.QueryAsync(It.IsAny<string>(), It.IsAny<MessageList>(), It.IsAny<QueryOptions?>(), It.IsAny<CancellationToken>()))
            .Returns((string input, MessageList history, QueryOptions? options, CancellationToken ct) =>
                SimulateToolTurnWithInjectionAsync(input, history, options, ct));
        return mock.Object;
    }

    private static async IAsyncEnumerable<QueryStreamChunk> SimulateToolTurnWithInjectionAsync(
        string input,
        MessageList history,
        QueryOptions? options,
        [EnumeratorCancellation] CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        history.AddUserMessage(input);
        if (options?.OnIterationStart is { } injector)
            await injector(history, ct);
        history.Add(new ApiMessage(MessageRole.Assistant, null, ToolCallEntry.BuildAssistantMetadata([
            new ToolCallEntry { Id = "call-1", Name = "read", Arguments = "{}" }
        ])));
        history.Add(new ApiMessage(MessageRole.Tool, "tool result", ToolCallEntry.BuildToolResultMetadata(ToolCallId.From("call-1"), "read")));
        history.AddAssistantMessage("final answer");
        yield return new QueryStreamChunk { Type = AgentStreamChunkType.Content, Content = "final answer" };
        yield return new QueryStreamChunk { Type = AgentStreamChunkType.Complete, Content = "final answer" };
    }

    /// <summary>TASK415 — 主代理路径步首把 steer 邮箱里该会话的输入排空进查询历史并清空邮箱
    ///（对齐 QueryLoopMiddleware.DrainSteerIntoQueryHistory；HasPendingIterationInput 反映待注入状态）。</summary>
    [Fact]
    public async Task MainAgentPath_IterationStart_DrainsSteerInputIntoQueryHistory() {
        var sessionId = SessionId.From("steer-session");
        var contextManager = new Mock<IChatContextManager>();
        contextManager.SetupGet(c => c.SessionId).Returns(sessionId);

        var history = new MessageList();
        history.AddSystemMessage("system prompt");
        contextManager.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(history);

        var transcript = new Mock<ITranscriptService>();
        transcript.Setup(t => t.AppendEntriesAsync(
                It.IsAny<SessionId>(), It.IsAny<IReadOnlyList<TranscriptEntry>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var mailbox = new SteerInputMailbox();
        mailbox.Enqueue(sessionId, "顺便把测试也补了");

        var services = new ServiceCollection();
        services.AddSingleton(contextManager.Object);
        services.AddSingleton(transcript.Object);
        services.AddSingleton<ISteerInputMailbox>(mailbox);
        var sp = services.BuildServiceProvider();

        var pendingStates = new List<bool>();
        var queryEngine = new Mock<IQueryEngine>();
        queryEngine.Setup(e => e.QueryAsync(It.IsAny<string>(), It.IsAny<MessageList>(), It.IsAny<QueryOptions?>(), It.IsAny<CancellationToken>()))
            .Returns((string input, MessageList h, QueryOptions? options, CancellationToken ct) =>
                SimulateSteerProbeTurnAsync(input, h, options, pendingStates, ct));

        var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: queryEngine.Object, logger: null, contextManager: contextManager.Object);
        var controller = new SessionController(
            new Mock<IChatService>().Object,
            new Mock<IEventConsumer>().Object,
            new TurnDiffService(),
            sessionId,
            sp,
            mainAgent: agent);

        var result = await controller.StreamResponseAsync("先看看代码", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded, result.ErrorMessage);
        // 步首注入前有待处理（true）→ 排空后无待处理（false）
        Assert.Equal([true, false], pendingStates);
        history.Should().Contain(m => m.Content != null && m.Content.Contains("顺便把测试也补了"));
        Assert.False(mailbox.HasPending(sessionId));
    }

    /// <summary>mock QueryEngine — 步首调用 OnIterationStart 前/后探测 HasPendingIterationInput（复刻真实引擎的注入时机）。</summary>
    private static async IAsyncEnumerable<QueryStreamChunk> SimulateSteerProbeTurnAsync(
        string input,
        MessageList history,
        QueryOptions? options,
        List<bool> pendingStates,
        [EnumeratorCancellation] CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        history.AddUserMessage(input);
        pendingStates.Add(options?.HasPendingIterationInput?.Invoke() == true);
        if (options?.OnIterationStart is { } injector)
            await injector(history, ct);
        pendingStates.Add(options?.HasPendingIterationInput?.Invoke() == true);
        yield return new QueryStreamChunk { Type = AgentStreamChunkType.Content, Content = "final answer" };
        yield return new QueryStreamChunk { Type = AgentStreamChunkType.Complete, Content = "final answer" };
    }

    /// <summary>模拟 ReAct 单轮：user → assistant(tool_call) → tool(result) → assistant(final)。</summary>
    private static async IAsyncEnumerable<QueryStreamChunk> SimulateToolTurnAsync(
        string input,
        MessageList history,
        [EnumeratorCancellation] CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        history.AddUserMessage(input);
        history.Add(new ApiMessage(MessageRole.Assistant, null, ToolCallEntry.BuildAssistantMetadata([
            new ToolCallEntry { Id = "call-1", Name = "read", Arguments = "{}" }
        ])));
        history.Add(new ApiMessage(MessageRole.Tool, "tool result", ToolCallEntry.BuildToolResultMetadata(ToolCallId.From("call-1"), "read")));
        history.AddAssistantMessage("final answer");
        yield return new QueryStreamChunk { Type = AgentStreamChunkType.Content, Content = "final answer" };
        yield return new QueryStreamChunk { Type = AgentStreamChunkType.Complete, Content = "final answer" };
    }
}