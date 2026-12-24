namespace Core.Tests.Agents.Coordinator;

/// <summary>
/// InProcessMailbox 消息去重单元测试 — 验证 MessageId 去重逻辑
/// </summary>
public sealed class InProcessMailboxDedupTests {
    private static AgentMsg CreateMessage(string messageId, string from = "sender", string to = "agent1") => new() {
        MessageId = MessageId.From(messageId),
        FromAgentId = AgentId.From(from),
        ToAgentId = AgentId.From(to),
        MessageType = "text",
        Content = "hello",
    };

    [Fact]
    public async Task SendAsync_SameMessageId_SecondCallReturnsFalse() {
        await using var mailbox = new InProcessMailbox();
        mailbox.RegisterAgent(AgentId.From("agent1"));
        var msg = CreateMessage("msg-001");

        var first = await mailbox.SendAsync(AgentId.From("agent1"), msg);
        var second = await mailbox.SendAsync(AgentId.From("agent1"), msg);

        first.Should().BeTrue();
        second.Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_DifferentMessageId_BothDelivered() {
        await using var mailbox = new InProcessMailbox();
        mailbox.RegisterAgent(AgentId.From("agent1"));

        var first = await mailbox.SendAsync(AgentId.From("agent1"), CreateMessage("msg-001"));
        var second = await mailbox.SendAsync(AgentId.From("agent1"), CreateMessage("msg-002"));

        first.Should().BeTrue();
        second.Should().BeTrue();
    }

    [Fact]
    public async Task DeliverInboundAsync_SameMessageId_SecondCallSkipped() {
        await using var mailbox = new InProcessMailbox();
        mailbox.RegisterAgent(AgentId.From("agent1"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("agent1"));
        var msg = CreateMessage("msg-001");

        await mailbox.DeliverInboundAsync(AgentId.From("agent1"), msg);
        await mailbox.DeliverInboundAsync(AgentId.From("agent1"), msg);

        var messages = new List<AgentMsg>();
        await foreach (var m in mailbox.ReceiveAsync(AgentId.From("agent1"), CancellationToken.None)) {
            messages.Add(m);
            if (messages.Count >= 1) break;
        }

        messages.Should().HaveCount(1);
    }

    [Fact]
    public async Task SendAsync_DifferentAgent_SameMessageId_BothDelivered() {
        await using var mailbox = new InProcessMailbox();
        mailbox.RegisterAgent(AgentId.From("agent1"));
        mailbox.RegisterAgent(AgentId.From("agent2"));
        var msg = CreateMessage("msg-001");

        var first = await mailbox.SendAsync(AgentId.From("agent1"), msg);
        var second = await mailbox.SendAsync(AgentId.From("agent2"), msg);

        first.Should().BeTrue();
        second.Should().BeTrue();
    }

    [Fact]
    public async Task UnregisterAgent_AfterUnregister_SameMessageId_CanDeliverAgain() {
        await using var mailbox = new InProcessMailbox();
        mailbox.RegisterAgent(AgentId.From("agent1"));
        var msg = CreateMessage("msg-001");

        await mailbox.SendAsync(AgentId.From("agent1"), msg);
        mailbox.UnregisterAgent(AgentId.From("agent1"));

        mailbox.RegisterAgent(AgentId.From("agent1"));
        var result = await mailbox.SendAsync(AgentId.From("agent1"), msg);

        result.Should().BeTrue();
    }

    [Fact]
    public async Task SendAsync_Duplicate_DoesNotPersistToMailbox() {
        var fileMailboxMock = new Mock<ITeammateMailboxService>();
        fileMailboxMock
            .Setup(m => m.SendAsync(It.IsAny<MailboxSendRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MailboxMessage { MessageId = MessageId.From("x"), FromAgentId = AgentId.From("a"), ToAgentId = AgentId.From("b"), MessageType = "t", Content = "c", SessionId = SessionId.From("s") });

        await using var mailbox = new InProcessMailbox(null, fileMailboxMock.Object);
        mailbox.RegisterAgent(AgentId.From("agent1"), SessionId.From("session1"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("agent1"));
        var msg = CreateMessage("msg-001");

        await mailbox.SendAsync(AgentId.From("agent1"), msg);
        await mailbox.SendAsync(AgentId.From("agent1"), msg);

        fileMailboxMock.Verify(m => m.SendAsync(It.IsAny<MailboxSendRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    private static async Task WaitForRegistrationAsync(InProcessMailbox mailbox, AgentId agentId) {
        for (var i = 0; i < 16; i++) {
            var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(500);
            while (DateTime.UtcNow < deadline) {
                if (mailbox.GetRegisteredAgents().Contains(agentId)) return;
                await Task.Delay(50);
            }
        }
        throw new TimeoutException($"Agent {agentId} not registered,重试16次×500ms全超时");
    }
}