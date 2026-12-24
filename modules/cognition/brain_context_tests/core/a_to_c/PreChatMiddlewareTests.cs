namespace Brain.Tests.Context;

/// <summary>
/// PreChatMiddleware 用户输入边界 — 斜杠命令的一次性内部提示词不得触发用户关键词/同义词工作流：
/// 那些工作流会改写提示词，并把「已自动注入 X」当成助手正文显示（/insights 曾把系统提示当洞察）。
/// </summary>
public sealed class PreChatMiddlewareTests {
    private static PreChatMiddleware Create(Mock<IChatPreprocessor> preprocessor) {
        var contextManager = new Mock<IChatContextManager>();
        contextManager.Setup(c => c.RecordPromptStateAsync(It.IsAny<AgentId?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PromptStateSnapshot {
                SystemPromptHash = "s",
                ToolSpecsHash = "t",
                ToolCount = 0,
                ToolNamesHash = "n",
                DynamicContentHash = "d",
            });
        var fileContext = new Mock<IChatFileContextService>();
        var options = new Mock<IChatOptionsFactory>();
        options.Setup(o => o.Create()).Returns(new ChatOptions());
        var tracker = new Mock<IEmptyResponseTracker>();

        return new PreChatMiddleware(
            contextManager.Object,
            preprocessor.Object,
            fileContext.Object,
            options.Object,
            tracker.Object);
    }

    private static async IAsyncEnumerable<ChatStreamEvent> NextAsync(
        ChatMiddlewareContext _,
        [EnumeratorCancellation] CancellationToken __) {
        yield return ChatStreamEvent.Text("answer");
        await Task.CompletedTask;
    }

    private static async Task<List<ChatStreamEvent>> CollectAsync(PreChatMiddleware middleware, ChatMiddlewareContext context) {
        var events = new List<ChatStreamEvent>();
        await foreach (var evt in middleware.InvokeAsync(context, NextAsync, CancellationToken.None)) {
            events.Add(evt);
        }
        return events;
    }

    [Fact]
    public async Task InvokeAsync_OneShotCommandPrompt_SkipsUserPromptKeywordInjection() {
        var preprocessor = new Mock<IChatPreprocessor>();
        preprocessor.Setup(p => p.AnalyzeAndInjectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PreprocessResult {
                KeywordResult = new(),
                SynonymInjectionIds = [],
                PromptInjectionInfo = "[系统提示: 不应出现在斜杠命令输出]",
            });
        preprocessor.Setup(p => p.PrepareContextAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        await using var middleware = Create(preprocessor);

        foreach (var spanName in new[] { "chat.send.sync", "chat.send.stream" }) {
            var context = new ChatMiddlewareContext {
                Message = "Analyze the following usage data",
                SpanName = spanName,
                SkipDToTPreCheck = true,
                ToolUseContext = new ToolUseContext(),
            };

            var events = await CollectAsync(middleware, context);

            preprocessor.Verify(p => p.AnalyzeAndInjectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
                "内部一次性提示词不是用户输入，不能跑用户关键词工作流");
            events.Should().NotContain(e => e.Content != null && e.Content.Contains("不应出现在斜杠命令输出"));
            events.Should().Contain(e => e.Content == "answer");
        }
    }

    [Fact]
    public async Task InvokeAsync_UserEventChat_StillAppliesKeywordInjection() {
        var preprocessor = new Mock<IChatPreprocessor>();
        preprocessor.Setup(p => p.AnalyzeAndInjectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PreprocessResult {
                KeywordResult = new(),
                SynonymInjectionIds = [],
                PromptInjectionInfo = "[系统提示: 用户输入注入]",
            });
        preprocessor.Setup(p => p.PrepareContextAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        await using var middleware = Create(preprocessor);
        var context = new ChatMiddlewareContext {
            Message = "帮我看下这个项目",
            SpanName = "chat.send.events",
            ToolUseContext = new ToolUseContext(),
        };

        var events = await CollectAsync(middleware, context);

        preprocessor.Verify(p => p.AnalyzeAndInjectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        events.Should().Contain(e => e.Content != null && e.Content.Contains("用户输入注入"));
    }
}
