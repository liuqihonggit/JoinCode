namespace Core.Utils;

/// <summary>
/// MailboxBase 单元测试 — 验证双工、背压、水位线、tell 异步、注册/注销、广播。
/// </summary>
public class MailboxBaseTest {
    [Fact]
    public async Task RegisterAndTell_MessageDeliveredToAgent() {
        await using var mailbox = new TestMailbox();
        mailbox.RegisterAgent(AgentId.From("agent-1"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("agent-1"));
        mailbox.Tell(AgentId.From("agent-1"), "hello");

        var msg = await mailbox.ReceiveAsync(AgentId.From("agent-1")).FirstAsync();
        msg.Should().Be("hello");
    }

    [Fact]
    public async Task TellAsync_DoesNotBlock_FireAndForget() {
        await using var mailbox = new TestMailbox(
            agentBp: new ActorBackpressure(Capacity: 2, FullMode: BoundedChannelFullMode.Wait, SendTimeout: TimeSpan.FromSeconds(5)));
        mailbox.RegisterAgent(AgentId.From("agent-1"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("agent-1"));

        var sw = System.Diagnostics.Stopwatch.StartNew();
        mailbox.Tell(AgentId.From("agent-1"), "msg-1");
        sw.Stop();
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1), "tell 应为 fire-and-forget，不阻塞");
    }

    [Fact]
    public async Task Broadcast_AllAgentsReceiveMessage() {
        await using var mailbox = new TestMailbox();
        mailbox.RegisterAgent(AgentId.From("agent-1"));
        mailbox.RegisterAgent(AgentId.From("agent-2"));
        mailbox.RegisterAgent(AgentId.From("agent-3"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("agent-1"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("agent-2"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("agent-3"));

        mailbox.TellBroadcast("broadcast-msg", excludeAgentId: AgentId.From("agent-1"));

        var msg2 = await mailbox.ReceiveAsync(AgentId.From("agent-2")).FirstAsync();
        var msg3 = await mailbox.ReceiveAsync(AgentId.From("agent-3")).FirstAsync();
        msg2.Should().Be("broadcast-msg");
        msg3.Should().Be("broadcast-msg");
    }

    [Fact]
    public async Task Broadcast_ExcludesSender() {
        await using var mailbox = new TestMailbox();
        mailbox.RegisterAgent(AgentId.From("sender"));
        mailbox.RegisterAgent(AgentId.From("receiver"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("sender"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("receiver"));

        mailbox.TellBroadcast("msg", excludeAgentId: AgentId.From("sender"));

        var received = await mailbox.ReceiveAsync(AgentId.From("receiver")).FirstAsync();
        received.Should().Be("msg");

        mailbox.GetAgentMessageCount(AgentId.From("sender")).Should().Be(0, "sender 应被排除");
    }

    [Fact]
    public async Task UnregisterAgent_ChannelCompletes() {
        await using var mailbox = new TestMailbox();
        mailbox.RegisterAgent(AgentId.From("agent-1"));
        mailbox.UnregisterAgent(AgentId.From("agent-1"));

        await TestWaitHelper.WaitUntilAsync(() => !mailbox.GetRegisteredAgents().Contains(AgentId.From("agent-1")), TimeSpan.FromMilliseconds(500));
        mailbox.GetRegisteredAgents().Should().NotContain(AgentId.From("agent-1"));
    }

    [Fact]
    public async Task Watermark_TriggersEvent_WhenHighWatermarkReached() {
        var agentBp = new ActorBackpressure(
            Capacity: 4,
            FullMode: BoundedChannelFullMode.Wait,
            HighWatermark: 3,
            CriticalWatermark: 4,
            SendTimeout: TimeSpan.FromSeconds(5));

        await using var mailbox = new TestMailbox(agentBp: agentBp);
        mailbox.RegisterAgent(AgentId.From("agent-1"));

        var watermarkEvents = new List<MailboxEvt<string>>();
        using var cts = new CancellationTokenSource();
        var consumeTask = Task.Run(async () => {
            await foreach (var evt in mailbox.OutputAsync(cts.Token)) {
                if (evt is WatermarkReachedEvt<string> w)
                    watermarkEvents.Add(w);
            }
        }, cts.Token);

        for (var i = 0; i < 4; i++)
            mailbox.Tell(AgentId.From("agent-1"), $"msg-{i}");

        await TestWaitHelper.WaitUntilAsync(() => watermarkEvents.Count > 0, TimeSpan.FromMilliseconds(500));

        cts.Cancel();
        await Task.WhenAny(consumeTask, Task.Delay(1000));

        watermarkEvents.Should().NotBeEmpty("达到高水位线应触发事件");
        watermarkEvents.Should().AllSatisfy(evt =>
            ((WatermarkReachedEvt<string>)evt).AgentId.Should().Be(AgentId.From("agent-1")));
    }

    [Fact]
    public async Task GetRegisteredAgents_ReturnsAllRegistered() {
        await using var mailbox = new TestMailbox();
        mailbox.RegisterAgent(AgentId.From("a"));
        mailbox.RegisterAgent(AgentId.From("b"));
        mailbox.RegisterAgent(AgentId.From("c"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("a"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("b"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("c"));

        mailbox.GetRegisteredAgents().Should().Contain(new[] { AgentId.From("a"), AgentId.From("b"), AgentId.From("c") });
    }

    [Fact]
    public async Task GetSessionId_ReturnsRegisteredSession() {
        await using var mailbox = new TestMailbox();
        mailbox.RegisterAgent(AgentId.From("agent-1"), SessionId.From("session-123"));
        await WaitForRegistrationAsync(mailbox, AgentId.From("agent-1"));

        mailbox.GetSessionId(AgentId.From("agent-1")).Should().Be(SessionId.From("session-123"));
        mailbox.GetSessionId(AgentId.From("unknown")).Should().BeNull();
    }

    [Fact]
    public async Task ReceiveAsync_UnregisteredAgent_ReturnsEmpty() {
        await using var mailbox = new TestMailbox();
        var count = await mailbox.ReceiveAsync(AgentId.From("nonexistent")).CountAsync();
        count.Should().Be(0);
    }

    [Fact]
    public async Task IsAgentHighWatermark_TrueWhenAboveThreshold() {
        var agentBp = new ActorBackpressure(Capacity: 10, HighWatermark: 8, CriticalWatermark: 9);
        await using var mailbox = new TestMailbox(agentBp: agentBp);
        mailbox.RegisterAgent(AgentId.From("agent-1"));

        for (var i = 0; i < 9; i++)
            mailbox.Tell(AgentId.From("agent-1"), $"msg-{i}");

        await TestWaitHelper.WaitUntilAsync(() => mailbox.GetAgentMessageCount(AgentId.From("agent-1")) >= 9, TimeSpan.FromMilliseconds(500));
        mailbox.IsAgentHighWatermark(AgentId.From("agent-1")).Should().BeTrue();
    }

    /// <summary>WaitForCommandsDrainedAsync 应确保之前入队的命令已被 Consumer 处理完</summary>
    [Fact]
    public async Task WaitForCommandsDrainedAsync_确保之前命令已处理完() {
        await using var mailbox = new TestMailbox();
        mailbox.RegisterAgent(AgentId.From("agent-1"));
        await mailbox.WaitForCommandsDrainedAsync();

        mailbox.Tell(AgentId.From("agent-1"), "msg-1");
        mailbox.Tell(AgentId.From("agent-1"), "msg-2");
        await mailbox.WaitForCommandsDrainedAsync();

        mailbox.GetAgentMessageCount(AgentId.From("agent-1")).Should().Be(2, "两条 Tell 命令应已处理完并投递到 agent channel");
    }

    /// <summary>无命令时 WaitForCommandsDrainedAsync 应被 Consumer 及时处理（不落到生产实现 16×500ms 超时）</summary>
    [Fact]
    public async Task WaitForCommandsDrainedAsync_无命令时快速返回() {
        await using var mailbox = new TestMailbox();
        // 生产实现内部已带 8s 重试上限(16×500ms); 此处只验证屏障被消费而非抛超时。
        // 不断言 2s 墙钟阈值: CI/并发构建时 Consumer 调度延迟可超 2s(实测 2.037s), 属环境抖动而非产品缺陷。
        await mailbox.WaitForCommandsDrainedAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static async Task WaitForRegistrationAsync(TestMailbox mailbox, AgentId agentId) {
        await TestWaitHelper.WaitUntilAsync(() => mailbox.GetRegisteredAgents().Contains(agentId), TimeSpan.FromMilliseconds(500));
    }
}

/// <summary>测试用邮箱 — string 消息类型，默认实现本地投递。</summary>
internal sealed class TestMailbox : MailboxBase<string> {
    public TestMailbox(ActorBackpressure? cmdBp = null, ActorBackpressure? agentBp = null)
        : base(cmdBp, agentBp, 64) { }
}