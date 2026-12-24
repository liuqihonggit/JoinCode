namespace Core.Tests.Agents.Coordinator;

/// <summary>
/// MailboxMessageSink 单元测试 — 验证跨进程消息投递到内存 Channel
/// </summary>
public sealed class MailboxMessageSinkTests {
    [Fact]
    public async Task DeliverAsync_CallsDeliverInboundAsync_MessageReachesChannel() {
        await using var mailbox = new InProcessMailbox();
        mailbox.RegisterAgent(AgentId.From("agent1"));
        await mailbox.WaitForCommandsDrainedAsync();
        var sink = new MailboxMessageSink(mailbox);
        var msg = new AgentMsg { FromAgentId = AgentId.From("sender"), ToAgentId = AgentId.From("agent1"), MessageType = "text", Content = "hello" };

        await sink.DeliverAsync(AgentId.From("agent1"), msg);

        var received = new List<AgentMsg>();
        await foreach (var m in mailbox.ReceiveAsync(AgentId.From("agent1"), CancellationToken.None)) {
            received.Add(m);
            break;
        }
        received.Should().HaveCount(1);
        received[0].Content.Should().Be("hello");
    }

    [Fact]
    public void Constructor_NonInProcessMailbox_Throws() {
        var mockMailbox = new Mock<IMailbox>();

        var act = () => new MailboxMessageSink(mockMailbox.Object);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task DeliverAsync_ExceptionInMailbox_DoesNotPropagate() {
        await using var mailbox = new InProcessMailbox();
        var sink = new MailboxMessageSink(mailbox);
        var msg = new AgentMsg { FromAgentId = AgentId.From("sender"), ToAgentId = AgentId.From("agent1"), MessageType = "text", Content = "hello" };

        var act = () => sink.DeliverAsync(AgentId.From("unregistered"), msg);

        await act.Should().NotThrowAsync();
    }
}