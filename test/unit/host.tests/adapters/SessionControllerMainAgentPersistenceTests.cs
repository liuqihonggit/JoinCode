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
        contextManager.SetupGet(c => c.SessionId).Returns("test-session");

        // 回合开始快照：仅系统消息（startCount 排除 System 后为 0）
        var startHistory = new MessageList();
        startHistory.AddSystemMessage("system prompt");

        // 回合结束快照：动态 System 插在对话前（模拟回合中注入的提醒），对话含完整工具轮次
        var endHistory = new MessageList();
        endHistory.AddSystemMessage("system prompt");
        endHistory.AddSystemMessage("dynamic reminder 1");
        endHistory.AddSystemMessage("dynamic reminder 2");
        endHistory.AddUserMessage("读取 README");
        endHistory.Add(new ApiMessage(MessageRole.Assistant, null, ToolCallEntry.BuildAssistantMetadata([
            new ToolCallEntry { Id = "call-1", Name = "read", Arguments = "{}" }
        ])));
        endHistory.Add(new ApiMessage(MessageRole.Tool, "tool result", ToolCallEntry.BuildToolResultMetadata("call-1", "read")));
        endHistory.AddAssistantMessage("final answer");

        // 调用序列：1=回合开始 startSnapshot，2=PreProcess 读系统提示词，3=AgentBase 取初始历史，4=PostProcess 取差量快照
        contextManager.SetupSequence(c => c.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(startHistory)
            .ReturnsAsync(startHistory)
            .ReturnsAsync(startHistory)
            .ReturnsAsync(endHistory);

        var transcript = new Mock<ITranscriptService>();
        transcript.Setup(t => t.AppendEntriesAsync(
                It.IsAny<string>(), It.IsAny<IReadOnlyList<TranscriptEntry>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var services = new ServiceCollection();
        services.AddSingleton(contextManager.Object);
        services.AddSingleton(transcript.Object);
        var sp = services.BuildServiceProvider();

        var agent = new AgentBase(
            task: string.Empty,
            options: null,
            queryEngine: CreateQueryEngineThatSimulatesToolTurns(),
            logger: null,
            name: "main",
            role: AgentRole.Coordinator,
            contextManager: contextManager.Object);
        var controller = new SessionController(
            new Mock<IChatService>().Object,
            new Mock<IEventConsumer>().Object,
            new TurnDiffService(),
            "test-session",
            sp,
            mainAgent: agent);

        var result = await controller.StreamResponseAsync("读取 README", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded, result.ErrorMessage);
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
            "test-session",
            It.Is<IReadOnlyList<TranscriptEntry>>(entries =>
                entries.Any(e => e.Role == "assistant" && e.Content == "(tool call)") &&
                entries.Any(e => e.Role == "tool" && e.Content == "tool result") &&
                entries.Count(e => e.Role == "assistant" && e.Content == "final answer") == 1),
            It.IsAny<CancellationToken>()), Times.Once);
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
        history.Add(new ApiMessage(MessageRole.Tool, "tool result", ToolCallEntry.BuildToolResultMetadata("call-1", "read")));
        history.AddAssistantMessage("final answer");
        yield return new QueryStreamChunk { Type = AgentStreamChunkType.Content, Content = "final answer" };
        yield return new QueryStreamChunk { Type = AgentStreamChunkType.Complete, Content = "final answer" };
    }
}