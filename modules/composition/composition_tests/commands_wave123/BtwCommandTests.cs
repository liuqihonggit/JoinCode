namespace Composition.Tests.Commands;

/// <summary>
/// /btw 隔离 fork 测试（对齐 TS runSideQuestion→runForkedAgent 语义）—
/// 主历史副本做前缀 + 独立 AgentBase 单轮执行（MaxIterations=1）+ 不写回主上下文
///（ContextManager 不注入天然隔离）；修复背景：原 ChatService 共享管道受主对话会话态
/// 影响偶发空响应。IQueryEngine 假体直证 fork 请求消息形态。
/// </summary>
public sealed class BtwCommandTests {
    /// <summary>假 IQueryEngine — 捕获收到的 chatHistory，返回固定单 content chunk。</summary>
    private sealed class CaptureQueryEngine : IQueryEngine {
        public MessageList? CapturedHistory { get; private set; }
        public string CapturedPrompt { get; private set; } = string.Empty;

        public Task<string> ExecuteQueryAsync(string query, CancellationToken cancellationToken = default)
            => Task.FromResult("侧边回答");

        public async IAsyncEnumerable<QueryStreamChunk> QueryAsync(
            string userInput, MessageList chatHistory,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default) {
            CapturedPrompt = userInput;
            CapturedHistory = chatHistory;
            await Task.Yield();
            yield return new QueryStreamChunk { Type = AgentStreamChunkType.Content, Content = "这是侧边回答。" };
        }

        public IAsyncEnumerable<QueryStreamChunk> QueryAsync(
            string userInput, MessageList chatHistory, QueryOptions? options, CancellationToken cancellationToken = default)
            => QueryAsync(userInput, chatHistory, cancellationToken);

        public JoinCode.Abstractions.LLM.IQueryService GetChatCompletionService()
            => throw new NotSupportedException("测试假体不提供查询服务");

        public JoinCode.Abstractions.LLM.IChatClient GetKernel()
            => throw new NotSupportedException("测试假体不提供 kernel");
    }

    private static ChatCommandContext CreateContext(IQueryEngine queryEngine, string arguments = "你好") {
        var services = new ServiceCollection();
        services.AddSingleton(queryEngine);
        var commandServices = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = services.BuildServiceProvider(),
        };
        return new ChatCommandContext {
            Arguments = arguments,
            CancellationToken = CancellationToken.None,
            Services = new CommandServiceProvider(commandServices),
        };
    }

    /// <summary>fork 调用 — 返回 QueryEngine 内容 chunk 聚合文本。</summary>
    [Fact]
    public async Task RunSideQuestion_AggregatesContentChunks() {
        var engine = new CaptureQueryEngine();
        var context = CreateContext(engine);

        var response = await BtwCommand.RunSideQuestionAsync(context, "你好");

        response.Should().Be("这是侧边回答。");
    }

    /// <summary>fork 消息形态 — 历史含 system-reminder 包裹的问题（对齐 TS wrappedQuestion）。</summary>
    [Fact]
    public async Task RunSideQuestion_WrapsQuestionWithReminder() {
        var engine = new CaptureQueryEngine();
        var context = CreateContext(engine);

        await BtwCommand.RunSideQuestionAsync(context, "什么是 SOLID?");

        engine.CapturedHistory.Should().NotBeNull();
        Assert.NotNull(engine.CapturedHistory);
        var history = engine.CapturedHistory;
        history.Count.Should().Be(1);
        var last = history[history.Count - 1];
        last.Role.Should().Be(MessageRole.User);
        last.Content.Should().Contain("侧边问题");
        last.Content.Should().Contain("什么是 SOLID?");
        last.Content.Should().Contain("没有任何可用工具");
    }

    [Fact]
    public async Task Execute_QuotedQuestion_StripsOuterQuotesBeforeForkCall() {
        var engine = new CaptureQueryEngine();
        var context = CreateContext(engine, arguments: "\"什么是 SOLID?\"");

        await CommandTestHarness.CaptureOutputAsync(() => new BtwCommand().ExecuteAsync(context));

        Assert.NotNull(engine.CapturedHistory);
        engine.CapturedHistory[engine.CapturedHistory.Count - 1].Content.Should()
            .Contain("什么是 SOLID?")
            .And.NotContain("\"什么是 SOLID?\"");
    }

    /// <summary>空参 — 用法提示不调引擎（捕获统一走 CommandTestHarness.CaptureOutputAsync —
    /// 全局互斥锁串行 SetOut 段，修复 CI 类间并行输出互串：裸 SetOut 曾与 LoginCommandTest
    /// 的 harness 捕获并发踩恢复链，本用例捕到空串/Login 捕到 /btw 输出）。</summary>
    [Fact]
    public async Task Execute_EmptyQuestion_ShowsUsageWithoutEngineCall() {
        var engine = new CaptureQueryEngine();
        var context = CreateContext(engine, arguments: "");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => new BtwCommand().ExecuteAsync(context));

        engine.CapturedHistory.Should().BeNull("空参不应触发 fork 调用");
        output.Should().Contain("用法: /btw");
    }
}
