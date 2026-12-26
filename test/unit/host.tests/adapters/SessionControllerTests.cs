namespace Host.Tests.Adapters;

public sealed class SessionControllerTests {
    [Fact]
    public async Task StreamResponseAsync_Success_ReturnsSuccessResult() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.Text("Hello "),
            ChatStreamEvent.Text("World"),
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test input", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        Assert.Equal("Hello World", result.Response);
        Assert.Equal("Hello World", controller.LastResponse);
    }

    [Fact]
    public async Task StreamResponseAsync_ToolEvents_DispatchedToConsumer() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.ToolStart("read_file", ToolCallId.From("call1"), "{\"path\":\"test.cs\"}"),
            ChatStreamEvent.ToolEnd("read_file", "file content", ToolCallId.From("call1"), false),
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        Assert.Single(consumer.ToolStarts);
        Assert.Equal("read_file", consumer.ToolStarts[0].toolName);
        Assert.Single(consumer.ToolEnds);
        Assert.Equal("read_file", consumer.ToolEnds[0].toolName);
        Assert.False(consumer.ToolEnds[0].isError);
    }

    /// <summary>
    /// TASK125 #46 — 结构化错误码必须原样传到消费方：权限拒绝等判定只认错误码，消费方拿不到就只能回去猜文本。
    /// </summary>
    [Fact]
    public async Task StreamResponseAsync_ToolEnd_ForwardsStructuredErrorCode() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.ToolEnd("Bash", "permission denied", ToolCallId.From("call1"), true, toolErrorCode: "PD002"),
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"));

        await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        var end = Assert.Single(consumer.ToolEnds);
        Assert.True(end.isError);
        Assert.Equal("PD002", end.errorCode);
    }

    /// <summary>TASK130-A5 — SystemNotice 旁白必须到达消费者，且不得并入助手正文（否则污染上下文历史）。</summary>
    [Fact]
    public async Task StreamResponseAsync_SystemNotice_DispatchedWithoutEnteringResponse() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.SystemNotice("hook: 已检查提交信息"),
            ChatStreamEvent.Text("answer"),
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("hook: 已检查提交信息", Assert.Single(consumer.SystemNotices));
        Assert.Equal("answer", result.Response);
        Assert.DoesNotContain("hook:", Assert.Single(consumer.TextEvents));
    }

    /// <summary>TASK135 — 回合内任意 hook 的 systemMessage 经旁白通道直达消费者；
    /// 回合结束后同一上下文再发布应被丢弃（捕获已释放）。</summary>
    [Fact]
    public async Task StreamResponseAsync_HookSystemMessage_DeliveredOnlyDuringTurn() {
        var consumer = new RecordingEventConsumer();
        var chatService = CreateHookPublishingChatService("来自 PreToolUse 的旁白");
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("来自 PreToolUse 的旁白", Assert.Single(consumer.SystemNotices));
        Assert.Equal("ok", result.Response);
        Assert.False(
            global::Core.Hooks.HookSystemMessageChannel.Publish(
                HookEvent.Stop, "回合外的旁白"),
            "回合捕获释放后不应再投递");
        Assert.Single(consumer.SystemNotices);
    }

    [Fact]
    public async Task StreamResponseAsync_Thinking_DispatchedToConsumer() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.Thinking("let me think..."),
            ChatStreamEvent.Text("answer"),
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        Assert.Equal("answer", result.Response);
        Assert.Single(consumer.ThinkingEvents);
        Assert.Equal("let me think...", consumer.ThinkingEvents[0]);
    }

    [Fact]
    public async Task StreamResponseAsync_Timeout_ReturnsTimeoutResult() {
        var chatService = CreateMockChatService(
            _ => new OperationCanceledException());
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.TimedOut);
    }

    [Fact]
    public async Task StreamResponseAsync_Error_ReturnsErrorResult() {
        var chatService = CreateMockChatService(
            _ => throw new InvalidOperationException("API error"));
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.False(result.Succeeded);
        Assert.Equal("API error", result.ErrorMessage);
    }

    [Fact]
    public async Task StreamResponseAsync_HttpRequestException_DoesNotRecordCrashSnapshot() {
        var chatService = CreateMockChatService(
            _ => throw new HttpRequestException("HTTP 400: 凭据已被上游拒绝"));
        var crashStore = new Mock<ICrashSnapshotStore>();
        var services = new ServiceCollection();
        services.AddSingleton(crashStore.Object);
        await using var sp = services.BuildServiceProvider();
        var controller = new SessionController(
            chatService, new RecordingEventConsumer(), new TurnDiffService(), SessionId.From("test-session"), serviceProvider: sp);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.False(result.Succeeded);
        crashStore.Verify(s => s.Add(It.IsAny<CrashSnapshot>()), Times.Never,
            "上游凭据拒绝是预期失败，不应污染崩溃快照");
    }

    [Fact]
    public async Task StreamResponseAsync_UnknownException_StillRecordsCrashSnapshot() {
        var chatService = CreateMockChatService(
            _ => throw new InvalidOperationException("middleware bug"));
        var crashStore = new Mock<ICrashSnapshotStore>();
        var services = new ServiceCollection();
        services.AddSingleton(crashStore.Object);
        await using var sp = services.BuildServiceProvider();
        var controller = new SessionController(
            chatService, new RecordingEventConsumer(), new TurnDiffService(), SessionId.From("test-session"), serviceProvider: sp);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.False(result.Succeeded);
        crashStore.Verify(s => s.Add(It.IsAny<CrashSnapshot>()), Times.Once,
            "未知程序缺陷仍须保留崩溃快照");
    }

    /// <summary>AggregateException（流式+非流式降级均失败）应解包内部异常消息，
    /// 不显示 "Both streaming and non-streaming fallback failed" 原始英文包装消息。</summary>
    [Fact]
    public async Task StreamResponseAsync_AggregateException_UnwrapsInnerMessages() {
        var inner1 = new System.Net.Http.HttpRequestException("流式请求失败 (HTTP 500)");
        var inner2 = new System.Net.Http.HttpRequestException("非流式降级也失败 (HTTP 500)");
        var aggEx = new AggregateException("Both streaming and non-streaming fallback failed", inner1, inner2);
        var chatService = CreateMockChatService(_ => aggEx);
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("流式和非流式请求均失败", result.ErrorMessage);
        Assert.Contains("流式请求失败 (HTTP 500)", result.ErrorMessage);
        Assert.Contains("非流式降级也失败 (HTTP 500)", result.ErrorMessage);
    }

    [Fact]
    public async Task StreamResponseAsync_LoopDetected_DispatchedToConsumer() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.LoopDetected(3, 0, "repeated pattern"),
            ChatStreamEvent.Text("ok"),
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        Assert.Single(consumer.LoopDetectedEvents);
        Assert.Equal(3, consumer.LoopDetectedEvents[0].triggerCount);
    }

    [Fact]
    public async Task StreamResponseAsync_ToolProgress_DispatchedToConsumer() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.ToolProgress("web_search", "query_update", "searching..."),
            ChatStreamEvent.Text("ok"),
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        Assert.Single(consumer.ToolProgressEvents);
        Assert.Equal("web_search", consumer.ToolProgressEvents[0].toolName);
        Assert.Equal("query_update", consumer.ToolProgressEvents[0].progressType);
    }

    /// <summary>TASK069 #16 — ChatStreamEvent.ElapsedTimeMs 必须贯通到 IEventConsumer.OnToolProgress
    /// （此前 ChatStreamEvent.ToolProgress 无 elapsed 字段，TUI 耗时显示无数据源）。</summary>
    [Fact]
    public async Task StreamResponseAsync_ToolProgress_CarriesElapsedTimeMsToConsumer() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.ToolProgress("Bash", "bash_progress", "out", null, 3200),
            ChatStreamEvent.Text("ok"),
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        Assert.Single(consumer.ToolProgressEvents);
        Assert.Equal(3200, consumer.ToolProgressEvents[0].elapsedTimeMs);
    }

    /// <summary>TASK069 #18 — ChatStreamEvent.IsRedacted 的 Thinking 事件走 OnThinkingRedacted
    /// （不进 ThinkingEvents — 脱敏块无 CoT 文本，UI 渲染存根）。</summary>
    [Fact]
    public async Task StreamResponseAsync_RedactedThinking_RoutesToOnThinkingRedacted() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.Thinking(string.Empty, redacted: true),
            ChatStreamEvent.Text("ok"),
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        Assert.Equal(1, consumer.RedactedThinkingCount);
        Assert.Empty(consumer.ThinkingEvents);
    }

    [Fact]
    public async Task StreamResponseAsync_TimingSummary_DispatchedToConsumer() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.TimingSummary("TTFT: 1.2s, Total: 3.5s"),
            ChatStreamEvent.Text("ok"),
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        Assert.Single(consumer.TimingSummaryEvents);
        Assert.Equal("TTFT: 1.2s, Total: 3.5s", consumer.TimingSummaryEvents[0]);
    }

    [Fact]
    public async Task StreamResponseAsync_Done_StoresThinkingContent() {
        var thinkingStore = new Mock<IThinkingStore>();
        thinkingStore.Setup(s => s.StoreAsync(It.IsAny<SessionId>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var services = new ServiceCollection();
        services.AddSingleton(thinkingStore.Object);
        var sp = services.BuildServiceProvider();

        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.Thinking("deep thought"),
            ChatStreamEvent.Text("answer"),
            ChatStreamEvent.Done(modelId: "gpt-4o")
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"), sp);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        thinkingStore.Verify(s => s.StoreAsync(SessionId.From("test-session"), "deep thought", "gpt-4o", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task StreamResponseAsync_EmptyEvents_ReturnsErrorNotSilentSuccess() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("空回复", result.ErrorMessage);
    }

    [Fact]
    public async Task StreamResponseAsync_ToolOnlyTurn_EmptyTextStaysSuccess() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.ToolStart("read_file", ToolCallId.From("call1"), "{}"),
            ChatStreamEvent.ToolEnd("read_file", "content", ToolCallId.From("call1"), false),
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task StreamResponseAsync_ThinkingOnlyTurn_EmptyTextStaysSuccess() {
        var events = new List<ChatStreamEvent>
        {
            ChatStreamEvent.Thinking("思考中"),
            ChatStreamEvent.Done()
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Stop_SetsIsRunningFalse() {
        var chatService = CreateMockChatService(Array.Empty<ChatStreamEvent>());
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        Assert.True(controller.IsRunning);
        controller.Stop();
        Assert.False(controller.IsRunning);
    }

    /// <summary>Done 携带真实 usage → 发射 OnContextUsage（M8-7 — 权威算法口径：
    /// IContextWindowResolver 窗口 + ICompactService.CalculateWarningState.PercentLeft）。</summary>
    [Fact]
    public async Task StreamResponseAsync_DoneWithUsage_EmitsContextUsageViaCompactAlgorithm() {
        var compact = new Mock<ICompactService>();
        compact.Setup(c => c.CalculateWarningState(150_000, 200_000))
            .Returns(new CompactWarningState {
                PercentLeft = 37,
                IsAboveWarningThreshold = false,
                IsAboveErrorThreshold = false,
                IsAboveAutoCompactThreshold = false,
                IsAtBlockingLimit = false,
                IsAboveSoftCompactThreshold = false,
            });
        var resolver = new Mock<IContextWindowResolver>();
        resolver.Setup(r => r.ResolveCurrentContextWindow()).Returns(200_000);
        var services = new ServiceCollection();
        services.AddSingleton(compact.Object);
        services.AddSingleton(resolver.Object);
        var sp = services.BuildServiceProvider();

        var events = new List<ChatStreamEvent> {
            ChatStreamEvent.Text("ok"),
            ChatStreamEvent.Done(usage: new TokenUsage(150_000, 500)),
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"), sp);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        var usage = Assert.Single(consumer.ContextUsages);
        Assert.Equal(150_000, usage.promptTokens);
        Assert.Equal(200_000, usage.contextWindowTokens);
        Assert.Equal(37, usage.percentLeft);
    }

    /// <summary>Done 携带 usage 但解析器/压缩服务不可达（无 sp）→ 朴素兜底（200K 窗口 + 窗口百分比）。</summary>
    [Fact]
    public async Task StreamResponseAsync_DoneWithUsage_NoServices_FallsBackToNaivePercent() {
        var events = new List<ChatStreamEvent> {
            ChatStreamEvent.Text("ok"),
            ChatStreamEvent.Done(usage: new TokenUsage(100_000, 200)),
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        var usage = Assert.Single(consumer.ContextUsages);
        Assert.Equal(100_000, usage.promptTokens);
        Assert.Equal(200_000, usage.contextWindowTokens);
        Assert.Equal(50, usage.percentLeft);
    }

    /// <summary>Done 无 usage（mock/无计量路径）→ 不发射 OnContextUsage（防噪音）。</summary>
    [Fact]
    public async Task StreamResponseAsync_DoneWithoutUsage_DoesNotEmitContextUsage() {
        var events = new List<ChatStreamEvent> {
            ChatStreamEvent.Text("ok"),
            ChatStreamEvent.Done(),
        };
        var chatService = CreateMockChatService(events);
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        Assert.Empty(consumer.ContextUsages);
    }

    [Fact]
    public async Task StreamResponseAsync_MainAgentPath_CallsSaveContext() {
        var queryEngine = CreateMockQueryEngine();
        await using var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: queryEngine, logger: null);

        var contextManager = new Mock<IChatContextManager>();
        contextManager.Setup(c => c.SaveContextAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        contextManager.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MessageList());

        var services = new ServiceCollection();
        services.AddSingleton(contextManager.Object);
        var sp = services.BuildServiceProvider();

        var chatService = CreateMockChatService(Array.Empty<ChatStreamEvent>());
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"), sp, mainAgent: agent);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        contextManager.Verify(c => c.SaveContextAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce,
            "主代理路径应在完成后调用 SaveContextAsync 持久化上下文");
    }

    /// <summary>mainAgent 路径应在完成后写 transcript 增量条目（对齐 TranscriptPersistMiddleware —
    /// mainAgent 绕过 ChatService 管道，PostProcessMainAgentAsync 手动补 transcript 持久化）。</summary>
    [Fact]
    public async Task StreamResponseAsync_MainAgentPath_WritesTranscriptEntries() {
        var queryEngine = CreateMockQueryEngine();
        await using var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: queryEngine, logger: null);

        var contextManager = new Mock<IChatContextManager>();
        contextManager.SetupGet(c => c.CurrentMessageCount).Returns(0);
        contextManager.SetupGet(c => c.SessionId).Returns(SessionId.From("test-session"));
        contextManager.Setup(c => c.AddAssistantMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        contextManager.Setup(c => c.SaveContextAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        // startSnapshot 在 PreProcess 前取（空）→ TASK145 注入快照读取 → 结束 snapshot 含 user+assistant
        contextManager.SetupSequence(c => c.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MessageList([]))
            .ReturnsAsync(new MessageList([]))
            .ReturnsAsync(new MessageList([
                new ApiMessage { Role = MessageRole.User, Content = "test" },
                new ApiMessage { Role = MessageRole.Assistant, Content = "Hello" },
            ]));

        var transcriptService = new Mock<ITranscriptService>();
        IReadOnlyList<TranscriptEntry>? capturedEntries = null;
        transcriptService.Setup(t => t.AppendEntriesAsync(It.IsAny<SessionId>(), It.IsAny<IReadOnlyList<TranscriptEntry>>(), It.IsAny<CancellationToken>()))
            .Callback((SessionId _, IReadOnlyList<TranscriptEntry> entries, CancellationToken _) => capturedEntries = entries)
            .Returns(Task.CompletedTask);

        var services = new ServiceCollection();
        services.AddSingleton(contextManager.Object);
        services.AddSingleton(transcriptService.Object);
        var sp = services.BuildServiceProvider();

        var chatService = CreateMockChatService(Array.Empty<ChatStreamEvent>());
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"), sp, mainAgent: agent);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded, result.ErrorMessage);
        transcriptService.Verify(t => t.AppendEntriesAsync(SessionId.From("test-session"), It.IsAny<IReadOnlyList<TranscriptEntry>>(), It.IsAny<CancellationToken>()), Times.Once,
            "主代理路径应在完成后写 transcript 增量条目");
        Assert.NotNull(capturedEntries);
        if (capturedEntries is not { } entries) return;
        Assert.Equal(2, entries.Count);
        Assert.Equal("user", entries[0].Role);
        Assert.Equal("test", entries[0].Content);
        Assert.Equal("assistant", entries[1].Role);
        Assert.Equal("Hello", entries[1].Content);
        Assert.Equal("test-model", entries[1].ModelId);
    }

    [Fact]
    public async Task StreamResponseAsync_MainAgentPath_CallsPreprocessor() {
        var queryEngine = CreateMockQueryEngine();
        await using var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: queryEngine, logger: null);

        var preprocessor = new Mock<IChatPreprocessor>();
        var fileContextService = new Mock<IChatFileContextService>();

        var services = new ServiceCollection();
        services.AddSingleton(preprocessor.Object);
        services.AddSingleton(fileContextService.Object);
        var sp = services.BuildServiceProvider();

        var chatService = CreateMockChatService(Array.Empty<ChatStreamEvent>());
        var consumer = new RecordingEventConsumer();
        var turnDiffService = new TurnDiffService();
        var controller = new SessionController(chatService, consumer, turnDiffService, SessionId.From("test-session"), sp, mainAgent: agent);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        preprocessor.Verify(p => p.AnalyzeAndInjectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.AtLeastOnce,
            "主代理路径应在执行前调用 AnalyzeAndInjectAsync 做预处理");
        fileContextService.Verify(f => f.UpdateFileContext(It.IsAny<string>()), Times.AtLeastOnce,
            "主代理路径应在执行前调用 UpdateFileContext 更新文件上下文");
    }

    /// <summary>TASK145 — 预处理完成后应把本轮真实注入的 System 消息（静态前缀 + 动态后缀）
    /// 通过 OnPromptInjected 交给消费方；用户消息不进入快照。</summary>
    [Fact]
    public async Task StreamResponseAsync_MainAgentPath_EmitsPromptInjectionSnapshot() {
        var queryEngine = CreateMockQueryEngine();
        await using var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: queryEngine, logger: null);

        var preprocessor = new Mock<IChatPreprocessor>();
        var fileContextService = new Mock<IChatFileContextService>();
        var contextManager = new Mock<IChatContextManager>();
        contextManager.Setup(c => c.RecordPromptStateAsync(It.IsAny<AgentId?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PromptStateSnapshot {
                SystemPromptHash = "sys",
                ToolSpecsHash = "tools",
                ToolCount = 0,
                ToolNamesHash = "names",
                DynamicContentHash = "dyn",
            });
        contextManager.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MessageList([
                new ApiMessage(MessageRole.System, "静态前缀正文"),
                new ApiMessage(MessageRole.System, "动态后缀正文"),
                new ApiMessage(MessageRole.User, "test"),
            ]));

        var services = new ServiceCollection();
        services.AddSingleton(preprocessor.Object);
        services.AddSingleton(fileContextService.Object);
        services.AddSingleton(contextManager.Object);
        var sp = services.BuildServiceProvider();

        var chatService = CreateMockChatService(Array.Empty<ChatStreamEvent>());
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"), sp, mainAgent: agent);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        var prompt = Assert.Single(consumer.PromptInjections);
        Assert.Equal("静态前缀正文\n\n动态后缀正文", prompt.SystemPrompt);
        Assert.DoesNotContain("test", prompt.SystemPrompt);
    }

    /// <summary>TASK145 — 工具清单附参数明细（名称/JSON Schema 类型/必填性/说明），
    /// 只纳入 BaseToolRegistry 命中的基础工具（请求 tools 字段同过滤）。</summary>
    [Fact]
    public async Task StreamResponseAsync_MainAgentPath_ToolInventory_IncludesParameterDetails() {
        var toolParam = new Mock<IToolParam>();
        toolParam.SetupGet(p => p.Name).Returns("file_path");
        toolParam.SetupGet(p => p.Description).Returns("文件路径");
        toolParam.SetupGet(p => p.ParameterType).Returns(typeof(string));
        toolParam.SetupGet(p => p.IsRequired).Returns(true);

        var toolDef = new Mock<IToolDef>();
        toolDef.SetupGet(f => f.Name).Returns("read");
        toolDef.SetupGet(f => f.Description).Returns("读取");
        toolDef.SetupGet(f => f.Parameters).Returns([toolParam.Object]);

        var toolGroup = new Mock<IToolGroup>();
        toolGroup.SetupGet(g => g.Functions).Returns([toolDef.Object]);

        var toolCollection = new Mock<IToolCollection>();
        toolCollection.Setup(c => c.GetPluginNames()).Returns(["base"]);
        toolCollection.Setup(c => c.GetPlugin("base")).Returns(toolGroup.Object);

        var kernel = new Mock<IChatClient>();
        kernel.SetupGet(k => k.Plugins).Returns(toolCollection.Object);

        var queryEngine = new Mock<IQueryEngine>();
        queryEngine.Setup(q => q.GetKernel()).Returns(kernel.Object);

        await using var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: queryEngine.Object, logger: null);

        var contextManager = new Mock<IChatContextManager>();
        contextManager.Setup(c => c.RecordPromptStateAsync(It.IsAny<AgentId?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PromptStateSnapshot {
                SystemPromptHash = "sys",
                ToolSpecsHash = "tools",
                ToolCount = 1,
                ToolNamesHash = "names",
                DynamicContentHash = "dyn",
            });
        contextManager.Setup(c => c.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MessageList([new ApiMessage(MessageRole.System, "系统提示词")]));

        var services = new ServiceCollection();
        services.AddSingleton(contextManager.Object);
        var sp = services.BuildServiceProvider();

        var chatService = CreateMockChatService(Array.Empty<ChatStreamEvent>());
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"), sp, mainAgent: agent);

        await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        var snapshot = Assert.Single(consumer.PromptInjections);
        Assert.Equal(1, snapshot.ToolCount);
        Assert.Contains("  read: 读取指定路径的文件内容", snapshot.ToolInventory);
        Assert.Contains("    - file_path (string, 必填): 文件路径", snapshot.ToolInventory);
    }

    /// <summary>
    /// showTurnDuration 接线（对齐 TS 默认 true 显示回合耗时）：无 WorkflowConfig 时默认显示。
    /// </summary>
    [Fact]
    public async Task StreamResponseAsync_MainAgentPath_Default_ShowsTimingSummary() {
        var queryEngine = CreateMockQueryEngine();
        await using var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: queryEngine, logger: null);

        var services = new ServiceCollection();
        var sp = services.BuildServiceProvider();

        var chatService = CreateMockChatService(Array.Empty<ChatStreamEvent>());
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"), sp, mainAgent: agent);

        await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        consumer.TimingSummaryEvents.Should().Contain(s => s.Contains("Total:"),
            "showTurnDuration 默认 true（对齐 TS）应显示回合耗时");
    }

    /// <summary>showTurnDuration=false 时抑制回合耗时显示（debuglog 开启时仍显示）。</summary>
    [Fact]
    public async Task StreamResponseAsync_MainAgentPath_ShowTurnDurationFalse_SuppressesTimingSummary() {
        var queryEngine = CreateMockQueryEngine();
        await using var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: queryEngine, logger: null);

        var services = new ServiceCollection();
        services.AddSingleton(new WorkflowConfig { ShowTurnDuration = false });
        var sp = services.BuildServiceProvider();

        var chatService = CreateMockChatService(Array.Empty<ChatStreamEvent>());
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"), sp, mainAgent: agent);

        await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        consumer.TimingSummaryEvents.Should().NotContain(s => s.Contains("Total:"),
            "showTurnDuration=false 应抑制回合耗时显示");
    }

    /// <summary>会话累计费用上报 — 主代理路径回合记账后 OnSessionCost 收到 ICostTracker 的会话累计值
    /// （TUI 常驻区费用行/statusline {cost} 数据源；上报在 RecordUsage 之后，值含本回合费用）。</summary>
    [Fact]
    public async Task StreamResponseAsync_MainAgentPath_EmitsSessionCostAfterRecordingUsage() {
        var sessionId = SessionId.From("test-session");
        var queryEngine = new Mock<IQueryEngine>();
        var chunks = new QueryStreamChunk[] {
            new() { Type = AgentStreamChunkType.Content, Content = "Hello" },
            new() { Type = AgentStreamChunkType.Complete, ModelId = "test-model", Usage = new TokenUsage(100, 50) }
        };
        queryEngine.Setup(e => e.QueryAsync(It.IsAny<string>(), It.IsAny<MessageList>(), It.IsAny<CancellationToken>()))
            .Returns((string input, MessageList history, CancellationToken ct) => EmitChunksAsync(chunks, ct));
        queryEngine.Setup(e => e.QueryAsync(It.IsAny<string>(), It.IsAny<MessageList>(), It.IsAny<QueryOptions?>(), It.IsAny<CancellationToken>()))
            .Returns((string input, MessageList history, QueryOptions? opts, CancellationToken ct) => EmitChunksAsync(chunks, ct));
        await using var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: queryEngine.Object, logger: null);

        var costTracker = new Mock<ICostTracker>();
        costTracker.Setup(t => t.GetSessionStatistics(sessionId)).Returns(new CostStatistics { TotalCostUsd = 0.0123m });
        var services = new ServiceCollection();
        services.AddSingleton(costTracker.Object);
        await using var sp = services.BuildServiceProvider();

        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(CreateMockChatService(Array.Empty<ChatStreamEvent>()), consumer, new TurnDiffService(), sessionId, sp, mainAgent: agent);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        Assert.Equal([0.0123m], consumer.SessionCosts);
        costTracker.Verify(t => t.RecordUsage(
            "test-model", 100, 50, 0, 0, It.IsAny<double>(), sessionId), Times.Once);
    }

    /// <summary>成本统计缺失容错 — ICostTracker.GetSessionStatistics 返回 null（精简实现/未配置统计的 mock）
    /// 时回合仍成功，不抛 NRE 也不误报 0 费用；RecordUsage 记账照常发生。</summary>
    [Fact]
    public async Task StreamResponseAsync_MainAgentPath_NullCostStatistics_DoesNotThrowOrEmitSessionCost() {
        var sessionId = SessionId.From("test-session");
        var queryEngine = new Mock<IQueryEngine>();
        var chunks = new QueryStreamChunk[] {
            new() { Type = AgentStreamChunkType.Content, Content = "Hello" },
            new() { Type = AgentStreamChunkType.Complete, ModelId = "test-model", Usage = new TokenUsage(100, 50) }
        };
        queryEngine.Setup(e => e.QueryAsync(It.IsAny<string>(), It.IsAny<MessageList>(), It.IsAny<CancellationToken>()))
            .Returns((string input, MessageList history, CancellationToken ct) => EmitChunksAsync(chunks, ct));
        queryEngine.Setup(e => e.QueryAsync(It.IsAny<string>(), It.IsAny<MessageList>(), It.IsAny<QueryOptions?>(), It.IsAny<CancellationToken>()))
            .Returns((string input, MessageList history, QueryOptions? opts, CancellationToken ct) => EmitChunksAsync(chunks, ct));
        await using var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: queryEngine.Object, logger: null);

        var costTracker = new Mock<ICostTracker>(); // GetSessionStatistics 默认返回 null
        var services = new ServiceCollection();
        services.AddSingleton(costTracker.Object);
        await using var sp = services.BuildServiceProvider();

        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(CreateMockChatService(Array.Empty<ChatStreamEvent>()), consumer, new TurnDiffService(), sessionId, sp, mainAgent: agent);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded);
        Assert.Empty(consumer.SessionCosts);
        costTracker.Verify(t => t.RecordUsage(
            "test-model", 100, 50, 0, 0, It.IsAny<double>(), sessionId), Times.Once);
    }

    private static IQueryEngine CreateMockQueryEngine() {
        var mock = new Mock<IQueryEngine>();
        var chunks = new QueryStreamChunk[]
        {
            new() { Type = AgentStreamChunkType.Content, Content = "Hello" },
            new() { Type = AgentStreamChunkType.Complete, ModelId = "test-model" }
        };
        mock.Setup(e => e.QueryAsync(It.IsAny<string>(), It.IsAny<MessageList>(), It.IsAny<CancellationToken>()))
            .Returns((string input, MessageList history, CancellationToken ct) => EmitChunksAsync(chunks, ct));
        mock.Setup(e => e.QueryAsync(It.IsAny<string>(), It.IsAny<MessageList>(), It.IsAny<QueryOptions?>(), It.IsAny<CancellationToken>()))
            .Returns((string input, MessageList history, QueryOptions? opts, CancellationToken ct) => EmitChunksAsync(chunks, ct));
        return mock.Object;
    }

    private static async IAsyncEnumerable<QueryStreamChunk> EmitChunksAsync(
        IReadOnlyList<QueryStreamChunk> chunks,
        [EnumeratorCancellation] CancellationToken ct) {
        foreach (var chunk in chunks) {
            ct.ThrowIfCancellationRequested();
            yield return chunk;
        }
    }

    /// <summary>Done usage 超阈值 → 回合后异步自动压缩（TASK070 C4/DSG046）：
    /// SendMessageAsync 生成摘要 → CompactHistoryAsync 压实 → OnCompactCompleted(isAuto:true)
    /// （OriginalTokens 为 Done 权威 PromptTokens）；LastAutoCompactTask 测试观察点消除时序不确定性。</summary>
    [Fact]
    public async Task StreamResponseAsync_DoneUsageAboveThreshold_RunsAutoCompactInBackground() {
        var (chatService, compactCalls) = CreateAutoCompactCapableChatService(
            events: [ChatStreamEvent.Text("ok"), ChatStreamEvent.Done(usage: new TokenUsage(150_000, 500))],
            historyMessages: 3,
            summaryText: "结构化摘要文本，用于压缩后的上下文恢复");
        var compact = new Mock<ICompactService>();
        compact.Setup(c => c.ShouldAutoCompact(150_000, 200_000)).Returns(true);
        compact.Setup(c => c.CalculateWarningState(It.IsAny<int>(), It.IsAny<int>()))
            .Returns(new CompactWarningState {
                PercentLeft = 25,
                IsAboveWarningThreshold = false,
                IsAboveErrorThreshold = false,
                IsAboveAutoCompactThreshold = false,
                IsAtBlockingLimit = false,
                IsAboveSoftCompactThreshold = false,
            });
        var resolver = new Mock<IContextWindowResolver>();
        resolver.Setup(r => r.ResolveCurrentContextWindow()).Returns(200_000);
        var sp = new ServiceCollection()
            .AddSingleton(compact.Object)
            .AddSingleton(resolver.Object)
            .BuildServiceProvider();
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"), sp);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);
        Assert.True(result.Succeeded, result.ErrorMessage);

        Assert.NotNull(controller.LastAutoCompactTask);
        await controller.LastAutoCompactTask.ConfigureAwait(true);

        Assert.Single(compactCalls);
        var completed = Assert.Single(consumer.CompactCompleted);
        Assert.Equal(3, completed.messagesSummarized);
        Assert.Equal(150_000, completed.originalTokens);
        Assert.Equal("结构化摘要文本，用于压缩后的上下文恢复".Length / 4, completed.compressedTokens);
        Assert.True(completed.isAuto);
    }

    /// <summary>usage 未达阈值 → 不触发压缩（无 LastAutoCompactTask、无 CompactHistory 调用、无事件）。</summary>
    [Fact]
    public async Task StreamResponseAsync_UsageBelowThreshold_SkipsAutoCompact() {
        var (chatService, compactCalls) = CreateAutoCompactCapableChatService(
            events: [ChatStreamEvent.Text("ok"), ChatStreamEvent.Done(usage: new TokenUsage(10_000, 500))],
            historyMessages: 3,
            summaryText: "unused");
        var compact = new Mock<ICompactService>();
        compact.Setup(c => c.ShouldAutoCompact(10_000, 200_000)).Returns(false);
        compact.Setup(c => c.CalculateWarningState(It.IsAny<int>(), It.IsAny<int>()))
            .Returns(new CompactWarningState {
                PercentLeft = 25,
                IsAboveWarningThreshold = false,
                IsAboveErrorThreshold = false,
                IsAboveAutoCompactThreshold = false,
                IsAtBlockingLimit = false,
                IsAboveSoftCompactThreshold = false,
            });
        var resolver = new Mock<IContextWindowResolver>();
        resolver.Setup(r => r.ResolveCurrentContextWindow()).Returns(200_000);
        var sp = new ServiceCollection()
            .AddSingleton(compact.Object)
            .AddSingleton(resolver.Object)
            .BuildServiceProvider();
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"), sp);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded, $"T={result.TimedOut} C={result.WasCancelled} E={result.ErrorMessage}");
        Assert.Null(controller.LastAutoCompactTask);
        Assert.Empty(compactCalls);
        Assert.Empty(consumer.CompactCompleted);
    }

    /// <summary>ICompactService 不可达（无 sp）→ 自动压缩静默跳过（不抛、不触发）。</summary>
    [Fact]
    public async Task StreamResponseAsync_NoCompactService_SkipsAutoCompact() {
        var (chatService, compactCalls) = CreateAutoCompactCapableChatService(
            events: [ChatStreamEvent.Text("ok"), ChatStreamEvent.Done(usage: new TokenUsage(150_000, 500))],
            historyMessages: 3,
            summaryText: "unused");
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService, consumer, new TurnDiffService(), SessionId.From("test-session"));

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        Assert.True(result.Succeeded, $"T={result.TimedOut} C={result.WasCancelled} E={result.ErrorMessage}");
        Assert.Null(controller.LastAutoCompactTask);
        Assert.Empty(compactCalls);
    }

    /// <summary>自动压缩后台失败（摘要 LLM 调用抛错）→ 回合产出不受影响（已成功返回），无 compact_completed 事件。</summary>
    [Fact]
    public async Task StreamResponseAsync_AutoCompactFailure_TurnStillSucceeds() {
        var chatService = new Mock<IChatService>();
        chatService.Setup(s => s.StreamWithEventsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IEventConsumer?>()))
            .Returns((string input, CancellationToken ct, IEventConsumer? _) => EmitEventsAsync(
                [ChatStreamEvent.Text("ok"), ChatStreamEvent.Done(usage: new TokenUsage(150_000, 500))], ct));
        chatService.Setup(s => s.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ApiMessageRecord> { new() { Role = "user", Content = "q" } });
        chatService.Setup(s => s.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("LLM 不可达"));
        var compact = new Mock<ICompactService>();
        compact.Setup(c => c.ShouldAutoCompact(150_000, 200_000)).Returns(true);
        compact.Setup(c => c.CalculateWarningState(It.IsAny<int>(), It.IsAny<int>()))
            .Returns(new CompactWarningState {
                PercentLeft = 25,
                IsAboveWarningThreshold = false,
                IsAboveErrorThreshold = false,
                IsAboveAutoCompactThreshold = false,
                IsAtBlockingLimit = false,
                IsAboveSoftCompactThreshold = false,
            });
        var resolver = new Mock<IContextWindowResolver>();
        resolver.Setup(r => r.ResolveCurrentContextWindow()).Returns(200_000);
        var sp = new ServiceCollection()
            .AddSingleton(compact.Object)
            .AddSingleton(resolver.Object)
            .BuildServiceProvider();
        var consumer = new RecordingEventConsumer();
        var controller = new SessionController(chatService.Object, consumer, new TurnDiffService(), SessionId.From("test-session"), sp);

        var result = await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);
        Assert.True(result.Succeeded, result.ErrorMessage);

        Assert.NotNull(controller.LastAutoCompactTask);
        await controller.LastAutoCompactTask.ConfigureAwait(true);

        Assert.Empty(consumer.CompactCompleted);
        Assert.Equal("ok", result.Response);
    }

    private static (IChatService Chat, List<string> CompactCalls) CreateAutoCompactCapableChatService(
        IReadOnlyList<ChatStreamEvent> events, int historyMessages, string summaryText) {
        var compactCalls = new List<string>();
        var mock = new Mock<IChatService>();
        mock.Setup(s => s.StreamWithEventsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IEventConsumer?>()))
            .Returns((string input, CancellationToken ct, IEventConsumer? _) => EmitEventsAsync(events, ct));
        mock.Setup(s => s.GetMessageListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enumerable.Range(0, historyMessages)
                .Select(_ => new ApiMessageRecord { Role = "user", Content = "消息内容" })
                .ToList());
        mock.Setup(s => s.SendMessageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(summaryText);
        mock.Setup(s => s.CompactHistoryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string summary, CancellationToken ct) => {
                compactCalls.Add(summary);
                return Task.CompletedTask;
            });
        return (mock.Object, compactCalls);
    }

    /// <summary>TASK070 E2/DSG046 — 主代理 RetryNotifier 绑定：构造期把 consumer.OnRetry 挂上
    /// AgentBase（→ BuildChatOptions → QueryOptions.OnRetry → QueryEngine 重试前回调），触发即上屏。</summary>
    [Fact]
    public async Task Constructor_WithMainAgent_BindsRetryNotifierToConsumer() {
        var queryEngine = CreateMockQueryEngine();
        await using var agent = new AgentBase(new AgentCreateContext { Task = string.Empty, Name = "main", Role = AgentRole.Coordinator }, options: null, queryEngine: queryEngine, logger: null);
        var consumer = new RecordingEventConsumer();
        _ = new SessionController(
            CreateMockChatService(Array.Empty<ChatStreamEvent>()), consumer, new TurnDiffService(), SessionId.From("test-session"), mainAgent: agent);

        agent.Ports.RetryNotifier.Should().NotBeNull("主代理路径构造期应绑定 RetryNotifier");
        Assert.NotNull(agent.Ports.RetryNotifier);
        agent.Ports.RetryNotifier(new QueryRetryNotification("连接超时", 1, 3, 1000));

        var retry = Assert.Single(consumer.Retries);
        Assert.Equal(("连接超时", 1, 3, 1000), retry);
    }

    /// <summary>无主代理（ChatService 直连路径）不绑定 — RetryNotifier 仅主代理语义。</summary>
    [Fact]
    public void Constructor_WithoutMainAgent_NoRetryBinding() {
        var consumer = new RecordingEventConsumer();
        // 无 mainAgent 构造不抛即可（无 agent 可挂）
        _ = new SessionController(CreateMockChatService(Array.Empty<ChatStreamEvent>()), consumer, new TurnDiffService(), SessionId.From("test-session"));
        Assert.Empty(consumer.Retries);
    }

    /// <summary>Complete chunk 带 StructuredOutput → LastStructuredOutput 被设置。</summary>
    [Fact]
    public void ApplyCompletionChunk_WithStructuredOutput_SetsLastStructuredOutput() {
        var controller = new SessionController(
            CreateMockChatService(Array.Empty<ChatStreamEvent>()),
            new RecordingEventConsumer(),
            new TurnDiffService(),
            SessionId.From("test-session"));

        var structuredJson = JsonDocument.Parse("""{"name":"test","value":42}""").RootElement.Clone();
        var chunk = new AgentStreamChunk {
            Type = AgentStreamChunkType.Complete,
            AgentId = AgentId.From("main"),
            StructuredOutput = structuredJson
        };

        controller.ApplyCompletionChunk(chunk);

        controller.LastStructuredOutput.Should().NotBeNull();
        if (controller.LastStructuredOutput is not { } structuredOutput) return;
        structuredOutput.GetProperty("name").GetString().Should().Be("test");
        structuredOutput.GetProperty("value").GetInt32().Should().Be(42);
    }

    /// <summary>Complete chunk 不带 StructuredOutput → LastStructuredOutput 保持 null。</summary>
    [Fact]
    public void ApplyCompletionChunk_WithoutStructuredOutput_KeepsLastStructuredOutputNull() {
        var controller = new SessionController(
            CreateMockChatService(Array.Empty<ChatStreamEvent>()),
            new RecordingEventConsumer(),
            new TurnDiffService(),
            SessionId.From("test-session"));

        var chunk = new AgentStreamChunk {
            Type = AgentStreamChunkType.Complete,
            AgentId = AgentId.From("main"),
            StopReason = "end_turn"
        };

        controller.ApplyCompletionChunk(chunk);

        controller.LastStructuredOutput.Should().BeNull();
    }

    /// <summary>回合开始时 LastStructuredOutput 被重置为 null（StreamResponseAsync 入口重置）。</summary>
    [Fact]
    public async Task StreamResponseAsync_ResetsLastStructuredOutputOnNewTurn() {
        var controller = new SessionController(
            CreateMockChatService([ChatStreamEvent.Text("ok"), ChatStreamEvent.Done()]),
            new RecordingEventConsumer(),
            new TurnDiffService(),
            SessionId.From("test-session"));

        // 先通过 ApplyCompletionChunk 设置 LastStructuredOutput
        var structuredJson = JsonDocument.Parse("""{"status":"done"}""").RootElement.Clone();
        controller.ApplyCompletionChunk(new AgentStreamChunk {
            Type = AgentStreamChunkType.Complete,
            AgentId = AgentId.From("main"),
            StructuredOutput = structuredJson
        });
        controller.LastStructuredOutput.Should().NotBeNull("前置条件：先设置 StructuredOutput");

        // 调用 StreamResponseAsync — 回合开始应重置 LastStructuredOutput 为 null
        await controller.StreamResponseAsync("test", CancellationToken.None).ConfigureAwait(true);

        controller.LastStructuredOutput.Should().BeNull("新回合开始时应重置 LastStructuredOutput");
    }

    private static IChatService CreateMockChatService(IReadOnlyList<ChatStreamEvent> events) {
        var mock = new Mock<IChatService>();
        mock.Setup(s => s.StreamWithEventsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IEventConsumer?>()))
            .Returns((string input, CancellationToken ct, IEventConsumer? _) => EmitEventsAsync(events, ct));
        return mock.Object;
    }

    /// <summary>TASK135 — 流枚举中途发布 hook 旁白，模拟工具链 hook 在本回合内产出 systemMessage。</summary>
    private static IChatService CreateHookPublishingChatService(string message) {
        var mock = new Mock<IChatService>();
        mock.Setup(s => s.StreamWithEventsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IEventConsumer?>()))
            .Returns((string _, CancellationToken ct, IEventConsumer? __) => PublishHookNoticeThenEmitAsync(message, ct));
        return mock.Object;
    }

    private static async IAsyncEnumerable<ChatStreamEvent> PublishHookNoticeThenEmitAsync(
        string message,
        [EnumeratorCancellation] CancellationToken ct) {
        global::Core.Hooks.HookSystemMessageChannel.Publish(HookEvent.PreToolUse, message)
            .Should().BeTrue("回合捕获应处于激活状态");
        ct.ThrowIfCancellationRequested();
        yield return ChatStreamEvent.Text("ok");
        yield return ChatStreamEvent.Done();
    }

    private static IChatService CreateMockChatService(Func<string, Exception> throwFunc, int delayMs = 0) {
        var mock = new Mock<IChatService>();
        mock.Setup(s => s.StreamWithEventsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IEventConsumer?>()))
            .Returns((string input, CancellationToken ct, IEventConsumer? _) => ThrowEventsAsync(throwFunc, input, delayMs, ct));
        return mock.Object;
    }

    private static async IAsyncEnumerable<ChatStreamEvent> EmitEventsAsync(
        IReadOnlyList<ChatStreamEvent> events,
        [EnumeratorCancellation] CancellationToken ct) {
        foreach (var evt in events) {
            ct.ThrowIfCancellationRequested();
            yield return evt;
        }
    }

    private static async IAsyncEnumerable<ChatStreamEvent> ThrowEventsAsync(
        Func<string, Exception> throwFunc,
        string input,
        int delayMs,
        [EnumeratorCancellation] CancellationToken ct) {
        if (delayMs > 0) {
            await Task.Delay(delayMs, ct).ConfigureAwait(true);
        }
        throw throwFunc(input);
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }

    private sealed class RecordingEventConsumer : IEventConsumer {
        public List<string> TextEvents { get; } = [];
        public List<string> ThinkingEvents { get; } = [];
        public List<(string toolName, ToolCallId? toolCallId, string? arguments)> ToolStarts { get; } = [];
        public List<(string toolName, string? resultText, ToolCallId? toolCallId, bool isError, string? errorCode)> ToolEnds { get; } = [];
        public List<(string toolName, string progressType, string? progressMessage, long? elapsedTimeMs)> ToolProgressEvents { get; } = [];
        public List<(int triggerCount, int loopStartIndex, string? repeatedPattern)> LoopDetectedEvents { get; } = [];
        public List<string> TimingSummaryEvents { get; } = [];
        public List<(TokenUsage? usage, string? modelId)> DoneEvents { get; } = [];
        public List<(int promptTokens, int contextWindowTokens, int percentLeft)> ContextUsages { get; } = [];
        public List<(int messagesSummarized, long originalTokens, long compressedTokens, bool isAuto)> CompactCompleted { get; } = [];
        public List<(string reason, int attempt, int maxRetries, int delayMs)> Retries { get; } = [];

        /// <summary>会话累计费用回调记录（OnSessionCost — 常驻区费用数据源）。</summary>
        public List<decimal> SessionCosts { get; } = [];

        /// <summary>显式实现（DIM 默认实现经类类型调用不可见）。</summary>
        public void OnSessionCost(decimal costUsd) => SessionCosts.Add(costUsd);

        /// <summary>TASK130-A5 — 系统旁白（hook systemMessage）回调记录。</summary>
        public List<string> SystemNotices { get; } = [];

        /// <summary>TASK145 — 每轮注入快照回调记录（系统提示词 + 本轮工具清单）。</summary>
        public List<PromptInjectionSnapshot> PromptInjections { get; } = [];

        public void OnText(string content) => TextEvents.Add(content);
        public void OnThinking(string thinking) => ThinkingEvents.Add(thinking);
        /// <summary>TASK069 #18 — 脱敏思考通知计数（与正常 ThinkingEvents 分开，断言互不污染）。</summary>
        public int RedactedThinkingCount { get; private set; }
        public void OnThinkingRedacted() => RedactedThinkingCount++;
        public void OnToolStart(string toolName, ToolCallId? toolCallId, string? arguments) => ToolStarts.Add((toolName, toolCallId, arguments));
        public void OnToolEnd(string toolName, string? resultText, ToolCallId? toolCallId, bool isError, StructuredPatchHunk[]? patch, string? errorCode = null) => ToolEnds.Add((toolName, resultText, toolCallId, isError, errorCode));
        public void OnToolProgress(string toolName, string progressType, string? progressMessage, long? elapsedTimeMs = null) => ToolProgressEvents.Add((toolName, progressType, progressMessage, elapsedTimeMs));
        public void OnLoopDetected(int triggerCount, int loopStartIndex, string? repeatedPattern) => LoopDetectedEvents.Add((triggerCount, loopStartIndex, repeatedPattern));
        public void OnTimingSummary(string summary) => TimingSummaryEvents.Add(summary);
        public void OnDone(TokenUsage? usage, string? modelId, string? stopReason = null) => DoneEvents.Add((usage, modelId));
        public void OnContextUsage(int promptTokens, int contextWindowTokens, int percentLeft) => ContextUsages.Add((promptTokens, contextWindowTokens, percentLeft));
        public void OnCompactCompleted(int messagesSummarized, long originalTokens, long compressedTokens, bool isAuto) => CompactCompleted.Add((messagesSummarized, originalTokens, compressedTokens, isAuto));
        public void OnRetry(string reason, int attempt, int maxRetries, int delayMs) => Retries.Add((reason, attempt, maxRetries, delayMs));

        /// <summary>TASK130-A5 — 显式实现（DIM 默认实现经类类型调用不可见，断言会永远空）。</summary>
        public void OnSystemNotice(string message) => SystemNotices.Add(message);

        /// <summary>TASK145 — 显式实现（同上 — DIM 经类类型调用不可见）。</summary>
        public void OnPromptInjected(PromptInjectionSnapshot snapshot) => PromptInjections.Add(snapshot);
    }
}