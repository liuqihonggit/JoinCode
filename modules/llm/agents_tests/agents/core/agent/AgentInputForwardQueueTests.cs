namespace Core.Agents.Tests.Unit.Agents;

/// <summary>
/// AgentInputForwardQueue 单元测试 — 验证用户输入转发队列的核心行为
/// </summary>
public class AgentInputForwardQueueTests {
    [Fact]
    public async Task TryDrain_UnregisteredAgent_ReturnsEmpty() {
        await using var queue = new AgentInputForwardQueue();
        var result = queue.TryDrain(AgentId.From("agent-nonexistent"));
        Assert.Empty(result);
    }

    [Fact]
    public async Task TryDrain_EmptyQueue_ReturnsEmpty() {
        await using var queue = new AgentInputForwardQueue();
        queue.Register(AgentId.From("agent-1"));
        var result = queue.TryDrain(AgentId.From("agent-1"));
        Assert.Empty(result);
    }

    [Fact]
    public async Task EnqueueThenTryDrain_ReturnsEnqueuedMessages() {
        await using var queue = new AgentInputForwardQueue();
        queue.Register(AgentId.From("agent-1"));

        await queue.EnqueueAsync(AgentId.From("agent-1"), "hello");
        await queue.EnqueueAsync(AgentId.From("agent-1"), "world");

        var result = queue.TryDrain(AgentId.From("agent-1"));
        Assert.Equal(2, result.Count);
        Assert.Equal("hello", result[0]);
        Assert.Equal("world", result[1]);
    }

    [Fact]
    public async Task TryDrain_ClearsQueue_SubsequentDrainReturnsEmpty() {
        await using var queue = new AgentInputForwardQueue();
        queue.Register(AgentId.From("agent-1"));

        await queue.EnqueueAsync(AgentId.From("agent-1"), "message-1");
        queue.TryDrain(AgentId.From("agent-1"));

        var secondDrain = queue.TryDrain(AgentId.From("agent-1"));
        Assert.Empty(secondDrain);
    }

    [Fact]
    public async Task HasPending_ReflectsQueueState() {
        await using var queue = new AgentInputForwardQueue();
        queue.Register(AgentId.From("agent-1"));

        Assert.False(queue.HasPending(AgentId.From("agent-1")));

        await queue.EnqueueAsync(AgentId.From("agent-1"), "pending-msg");
        Assert.True(queue.HasPending(AgentId.From("agent-1")));

        queue.TryDrain(AgentId.From("agent-1"));
        Assert.False(queue.HasPending(AgentId.From("agent-1")));
    }

    [Fact]
    public async Task Unregister_CompletesChannel_SubsequentEnqueueDoesNotThrow() {
        await using var queue = new AgentInputForwardQueue();
        queue.Register(AgentId.From("agent-1"));
        await queue.EnqueueAsync(AgentId.From("agent-1"), "before-unregister");

        queue.Unregister(AgentId.From("agent-1"));

        await queue.EnqueueAsync(AgentId.From("agent-1"), "after-unregister");
        Assert.False(queue.HasPending(AgentId.From("agent-1")));
    }

    [Fact]
    public async Task MultipleAgents_HaveIndependentQueues() {
        await using var queue = new AgentInputForwardQueue();
        queue.Register(AgentId.From("agent-a"));
        queue.Register(AgentId.From("agent-b"));

        await queue.EnqueueAsync(AgentId.From("agent-a"), "msg-for-a");
        await queue.EnqueueAsync(AgentId.From("agent-b"), "msg-for-b");

        var drainA = queue.TryDrain(AgentId.From("agent-a"));
        var drainB = queue.TryDrain(AgentId.From("agent-b"));

        Assert.Single(drainA);
        Assert.Equal("msg-for-a", drainA[0]);
        Assert.Single(drainB);
        Assert.Equal("msg-for-b", drainB[0]);
    }

    [Fact]
    public async Task EnqueueAsync_NullOrWhitespaceInput_Throws() {
        await using var queue = new AgentInputForwardQueue();
        queue.Register(AgentId.From("agent-1"));

        await Assert.ThrowsAsync<ArgumentException>(() => queue.EnqueueAsync(AgentId.From("agent-1"), ""));
        await Assert.ThrowsAsync<ArgumentException>(() => queue.EnqueueAsync(AgentId.From("agent-1"), "   "));
    }

    [Fact]
    public async Task Register_NullOrWhitespaceAgentId_Throws() {
        await using var queue = new AgentInputForwardQueue();
        Assert.Throws<ArgumentException>(() => queue.Register(AgentId.From("")));
        Assert.Throws<ArgumentException>(() => queue.Register(AgentId.From("   ")));
    }
}