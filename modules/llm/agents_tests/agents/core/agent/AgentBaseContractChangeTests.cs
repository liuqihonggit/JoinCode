namespace Core.Agents.Tests.Unit.Agents;


/// <summary>
/// T5.0: Worker 主循环查邮箱 — ContractChangeNotifications 队列消费测试
/// 验证每轮 LLM 调用前消费契约变更通知，追加到 chatHistory
/// </summary>
public sealed class AgentBaseContractChangeTests {
    private static Mock<IQueryEngine> CreateQueryEngineMock() {
        var mock = new Mock<IQueryEngine>();
        mock.Setup(x => x.QueryAsync(It.IsAny<string>(), It.IsAny<MessageList>(), It.IsAny<QueryOptions?>(), It.IsAny<CancellationToken>()))
            .Returns(Array.Empty<QueryStreamChunk>().ToAsyncEnumerable());
        return mock;
    }

    [Fact]
    public async Task ExecuteAsync_WithContractChange_ShouldAddNotificationToChatHistory() {
        var queryEngine = CreateQueryEngineMock();
        var initialMessages = new MessageList();
        initialMessages.AddSystemMessage("test system");

        var options = new SubAgentOptions { MaxIterations = 1, InitialMessageList = initialMessages };
        await using var agent = new AgentBase(new AgentCreateContext { Task = "test task" }, options: options, queryEngine: queryEngine.Object, logger: null);
        var queue = new ConcurrentQueue<string>();
        queue.Enqueue("IFoo 接口签名变更");
        agent.Ports.ContractChangeNotifications = queue;

        await agent.ExecuteAsync();

        initialMessages.Should().Contain(m => m.Content != null && m.Content.Contains("[契约变更通知]") && m.Content.Contains("IFoo 接口签名变更"));
    }

    [Fact]
    public async Task ExecuteAsync_WithMultipleContractChanges_ShouldAddAllNotifications() {
        var queryEngine = CreateQueryEngineMock();
        var initialMessages = new MessageList();
        initialMessages.AddSystemMessage("test system");

        var options = new SubAgentOptions { MaxIterations = 1, InitialMessageList = initialMessages };
        await using var agent = new AgentBase(new AgentCreateContext { Task = "test task" }, options: options, queryEngine: queryEngine.Object, logger: null);
        var queue = new ConcurrentQueue<string>();
        queue.Enqueue("变更1: IFoo");
        queue.Enqueue("变更2: IBar");
        agent.Ports.ContractChangeNotifications = queue;

        await agent.ExecuteAsync();

        initialMessages.Should().Contain(m => m.Content != null && m.Content.Contains("变更1: IFoo"));
        initialMessages.Should().Contain(m => m.Content != null && m.Content.Contains("变更2: IBar"));
    }

    [Fact]
    public async Task ExecuteAsync_WithEmptyContractChangeQueue_ShouldNotAddNotification() {
        var queryEngine = CreateQueryEngineMock();
        var initialMessages = new MessageList();
        initialMessages.AddSystemMessage("test system");

        var options = new SubAgentOptions { MaxIterations = 1, InitialMessageList = initialMessages };
        await using var agent = new AgentBase(new AgentCreateContext { Task = "test task" }, options: options, queryEngine: queryEngine.Object, logger: null);
        agent.Ports.ContractChangeNotifications = new ConcurrentQueue<string>();

        await agent.ExecuteAsync();

        initialMessages.Should().NotContain(m => m.Content != null && m.Content.Contains("[契约变更通知]"));
    }

    [Fact]
    public async Task ExecuteAsync_WithNullContractChangeQueue_ShouldNotThrow() {
        var queryEngine = CreateQueryEngineMock();
        var options = new SubAgentOptions { MaxIterations = 1 };
        await using var agent = new AgentBase(new AgentCreateContext { Task = "test task" }, options: options, queryEngine: queryEngine.Object, logger: null);

        var act = () => agent.ExecuteAsync();
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task ExecuteAsync_ContractChangeQueue_ShouldBeDrainedAfterExecution() {
        var queryEngine = CreateQueryEngineMock();
        var initialMessages = new MessageList();
        initialMessages.AddSystemMessage("test system");

        var options = new SubAgentOptions { MaxIterations = 1, InitialMessageList = initialMessages };
        await using var agent = new AgentBase(new AgentCreateContext { Task = "test task" }, options: options, queryEngine: queryEngine.Object, logger: null);
        var queue = new ConcurrentQueue<string>();
        queue.Enqueue("变更内容");
        agent.Ports.ContractChangeNotifications = queue;

        await agent.ExecuteAsync();

        queue.Should().BeEmpty();
    }

    [Fact]
    public async Task ExecuteAsync_WithMaturedDeferredMail_ShouldAddToChatHistory() {
        var queryEngine = CreateQueryEngineMock();
        var initialMessages = new MessageList();
        initialMessages.AddSystemMessage("test system");

        var options = new SubAgentOptions { MaxIterations = 1, InitialMessageList = initialMessages };
        await using var agent = new AgentBase(new AgentCreateContext { Task = "test task" }, options: options, queryEngine: queryEngine.Object, logger: null);

        var queue = new ConcurrentQueue<string>();
        queue.Enqueue("任务进行中");
        agent.Ports.ContractChangeNotifications = queue;

        var mail = new DeferredMail {
            To = agent.ObjectId.UniqueId,
            From = "w1",
            Subject = "测试文件冲突",
            Body = "Foo.test.cs 变更",
            OpenAfterTurns = 1,
            Marker = MailMarker.TestFileConflict,
            CreatedAt = DateTimeOffset.UtcNow
        };
        var mailMock = new Mock<IDeferredMailService>();
        mailMock.Setup(x => x.TickTurns(It.IsAny<AgentId>())).Returns(new List<DeferredMail> { mail }.AsReadOnly());
        mailMock.Setup(x => x.FlushOnTaskEnd(It.IsAny<AgentId>(), It.IsAny<MailMarker?>())).Returns(Array.Empty<DeferredMail>().AsReadOnly());
        agent.Ports.DeferredMailService = mailMock.Object;

        await agent.ExecuteAsync();

        initialMessages.Should().Contain(m => m.Content != null && m.Content.Contains("[延迟邮件]") && m.Content.Contains("Foo.test.cs 变更"));
    }

    [Fact]
    public async Task ExecuteAsync_WithNullDeferredMailService_ShouldNotThrow() {
        var queryEngine = CreateQueryEngineMock();
        var options = new SubAgentOptions { MaxIterations = 1 };
        await using var agent = new AgentBase(new AgentCreateContext { Task = "test task" }, options: options, queryEngine: queryEngine.Object, logger: null);

        var act = () => agent.ExecuteAsync();
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task ExecuteAsync_IdleWithDeferredMail_ShouldReadImmediately() {
        var queryEngine = CreateQueryEngineMock();
        var initialMessages = new MessageList();
        initialMessages.AddSystemMessage("test system");

        var options = new SubAgentOptions { MaxIterations = 1, InitialMessageList = initialMessages };
        await using var agent = new AgentBase(new AgentCreateContext { Task = "test task" }, options: options, queryEngine: queryEngine.Object, logger: null);

        var mail = new DeferredMail {
            To = agent.ObjectId.UniqueId,
            From = "captain",
            Subject = "拉取通知",
            Body = "队长已改热文件, 请 pull",
            OpenAfterTurns = 100,
            Marker = MailMarker.HotFileConflict,
            CreatedAt = DateTimeOffset.UtcNow
        };
        var mailMock = new Mock<IDeferredMailService>();
        mailMock.Setup(x => x.FlushOnTaskEnd(It.IsAny<AgentId>(), It.IsAny<MailMarker?>())).Returns(new List<DeferredMail> { mail }.AsReadOnly());
        mailMock.Setup(x => x.TickTurns(It.IsAny<AgentId>())).Returns(Array.Empty<DeferredMail>().AsReadOnly());
        agent.Ports.DeferredMailService = mailMock.Object;

        await agent.ExecuteAsync();

        initialMessages.Should().Contain(m => m.Content != null && m.Content.Contains("[延迟邮件]") && m.Content.Contains("请 pull"), "空闲时未到期邮件也应立即读取");
    }

    [Fact]
    public async Task ExecuteAsync_WithTaskInput_ShouldNotReadImmaturedMail() {
        var queryEngine = CreateQueryEngineMock();
        var initialMessages = new MessageList();
        initialMessages.AddSystemMessage("test system");

        var options = new SubAgentOptions { MaxIterations = 1, InitialMessageList = initialMessages };
        await using var agent = new AgentBase(new AgentCreateContext { Task = "test task" }, options: options, queryEngine: queryEngine.Object, logger: null);

        var queue = new ConcurrentQueue<string>();
        queue.Enqueue("IFoo 变更");
        agent.Ports.ContractChangeNotifications = queue;

        var immatured = new DeferredMail {
            To = agent.ObjectId.UniqueId,
            From = "captain",
            Subject = "不应出现",
            Body = "未到期不应立即读",
            OpenAfterTurns = 100,
            Marker = MailMarker.HotFileConflict,
            CreatedAt = DateTimeOffset.UtcNow
        };
        var mailMock = new Mock<IDeferredMailService>();
        mailMock.Setup(x => x.TickTurns(It.IsAny<AgentId>())).Returns(Array.Empty<DeferredMail>().AsReadOnly());
        mailMock.Setup(x => x.FlushOnTaskEnd(It.IsAny<AgentId>(), It.IsAny<MailMarker?>())).Returns(new List<DeferredMail> { immatured }.AsReadOnly());
        agent.Ports.DeferredMailService = mailMock.Object;

        await agent.ExecuteAsync();

        initialMessages.Should().NotContain(m => m.Content != null && m.Content.Contains("不应出现"), "有任务时不应立即读未到期邮件");
        initialMessages.Should().Contain(m => m.Content != null && m.Content.Contains("IFoo 变更"), "契约通知应正常消费");
    }
}