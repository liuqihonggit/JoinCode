namespace Infrastructure.Pipeline;

public sealed class AgentNotificationQueueTests {
    [Fact]
    public async Task Enqueue_DequeueAll_ReturnsAllNotifications() {
        await using var queue = new AgentNotificationQueue();
        queue.Enqueue(null, "<task-notification>test1</task-notification>");
        queue.Enqueue(null, "<task-notification>test2</task-notification>");

        queue.HasPendingNotifications.Should().BeTrue();

        var results = queue.DequeueAll();
        results.Should().HaveCount(2);
        results[0].Xml.Should().Contain("test1");
        results[1].Xml.Should().Contain("test2");

        queue.HasPendingNotifications.Should().BeFalse();
    }

    [Fact]
    public async Task DequeueAll_WithAgentId_FiltersByTarget() {
        await using var queue = new AgentNotificationQueue();
        queue.Enqueue(AgentId.From("agent-1"), "notification-for-1");
        queue.Enqueue(AgentId.From("agent-2"), "notification-for-2");
        queue.Enqueue(null, "notification-for-main");

        var results = queue.DequeueAll(AgentId.From("agent-1"));
        results.Should().HaveCount(2);
        results.Should().Contain(n => n.Xml == "notification-for-1");
        results.Should().Contain(n => n.Xml == "notification-for-main");
        results.Should().NotContain(n => n.Xml == "notification-for-2");
    }

    [Fact]
    public async Task DequeueAll_EmptyQueue_ReturnsEmpty() {
        await using var queue = new AgentNotificationQueue();
        queue.HasPendingNotifications.Should().BeFalse();
        queue.DequeueAll().Should().BeEmpty();
    }

    [Fact]
    public async Task DequeueAll_DrainsQueue_SecondCallReturnsEmpty() {
        await using var queue = new AgentNotificationQueue();
        queue.Enqueue(null, "test");

        queue.DequeueAll().Should().HaveCount(1);
        queue.DequeueAll().Should().BeEmpty();
    }

    [Fact]
    public async Task DequeueAll_ForOneAgent_DoesNotDropOtherAgentsNotifications() {
        await using var queue = new AgentNotificationQueue();
        queue.Enqueue(AgentId.From("agent-1"), "notification-for-1");
        queue.Enqueue(AgentId.From("agent-2"), "notification-for-2");

        queue.DequeueAll(AgentId.From("agent-1")).Should().ContainSingle(n => n.Xml == "notification-for-1");

        var forAgent2 = queue.DequeueAll(AgentId.From("agent-2"));
        forAgent2.Should().ContainSingle(n => n.Xml == "notification-for-2");
    }

    [Fact]
    public async Task DequeueAll_ForMainAgentId_DoesNotDrainOtherAgentsNotifications() {
        await using var queue = new AgentNotificationQueue();
        queue.Enqueue(AgentId.From("main"), "notification-for-main");
        queue.Enqueue(AgentId.From("agent-1"), "notification-for-1");

        var forMain = queue.DequeueAll(AgentId.From("main"));
        forMain.Should().ContainSingle(n => n.Xml == "notification-for-main");

        queue.DequeueAll(AgentId.From("agent-1")).Should().ContainSingle(n => n.Xml == "notification-for-1");
    }

    [Fact]
    public async Task Enqueue_NullTargetAgentId_AcceptedByAll() {
        await using var queue = new AgentNotificationQueue();
        queue.Enqueue(null, "main-notification");

        var forMain = queue.DequeueAll(null);
        forMain.Should().HaveCount(1);

        queue.Enqueue(null, "another-main");
        var forAgent = queue.DequeueAll(AgentId.From("any-agent"));
        forAgent.Should().HaveCount(1);
    }

    [Fact]
    public async Task QueuedNotification_HasEnqueuedAt() {
        await using var queue = new AgentNotificationQueue();
        var before = DateTime.UtcNow.AddSeconds(-1);
        queue.Enqueue(null, "test");
        var after = DateTime.UtcNow.AddSeconds(1);

        var results = queue.DequeueAll();
        results[0].EnqueuedAt.Should().BeOnOrAfter(before);
        results[0].EnqueuedAt.Should().BeOnOrBefore(after);
    }

    [Fact]
    public async Task EnqueueNotice_AssertionThenFact_DeliversOnlyFact() {
        await using var queue = new AgentNotificationQueue();
        queue.EnqueueNotice(null, "warning", "task:x", NoticeKind.Warning, "x");
        queue.EnqueueNotice(null, "completed", "task:x", NoticeKind.Fact, "x");

        var results = queue.DequeueAll();

        results.Should().ContainSingle("完成事实到达后，同键断言不得再作为一封邮件出现（DSG058）");
        results[0].Xml.Should().Be("completed");
        results[0].Kind.Should().Be(NoticeKind.Fact);
    }

    [Fact]
    public async Task EnqueueNotice_LowerAssertionAfterHigher_IsDropped() {
        await using var queue = new AgentNotificationQueue();
        queue.EnqueueNotice(null, "expired", "pid:42", NoticeKind.Expired, "42");
        queue.EnqueueNotice(null, "warning", "pid:42", NoticeKind.Warning, "42");

        var results = queue.DequeueAll();

        results.Should().ContainSingle();
        results[0].Xml.Should().Be("expired", "同级/低级的迟到告警没有新信息");
    }

    [Fact]
    public async Task EnqueueNotice_FactThenAssertion_DropsLateAssertion() {
        await using var queue = new AgentNotificationQueue();
        queue.EnqueueNotice(null, "completed", "pid:42", NoticeKind.Fact, "42");
        queue.EnqueueNotice(null, "warning", "pid:42", NoticeKind.Warning, "42");

        var results = queue.DequeueAll();

        results.Should().ContainSingle();
        results[0].Xml.Should().Be("completed");
    }

    [Fact]
    public async Task EnqueueNotice_TwoFactsForSameKey_BothKept() {
        await using var queue = new AgentNotificationQueue();
        queue.EnqueueNotice(null, "killed", "task:x", NoticeKind.Fact, "x");
        queue.EnqueueNotice(null, "completed", "task:x", NoticeKind.Fact, "x");

        var results = queue.DequeueAll();

        results.Should().HaveCount(2, "killed 后 completed 是两条事实，不能吞");
    }

    [Fact]
    public void NotificationCompaction_DropsAssertionWhoseHandleIsGone() {
        var items = new List<QueuedNotification> {
            new() { Xml = "warning", Kind = NoticeKind.Warning, Key = "pid:42", Handle = "42" },
            new() { Xml = "completed", Kind = NoticeKind.Fact, Key = "task:x", Handle = "x" },
        };

        var kept = NotificationCompaction.DropStaleAssertions(
            items, new HashSet<string>(["x"], StringComparer.OrdinalIgnoreCase));

        kept.Should().ContainSingle().Which.Xml.Should().Be("completed");
    }

    [Fact]
    public void NotificationCompaction_UnknownRunningSet_FailsOpen() {
        var items = new List<QueuedNotification> {
            new() { Xml = "warning", Kind = NoticeKind.Warning, Key = "pid:42", Handle = "42" },
        };

        NotificationCompaction.DropStaleAssertions(items, runningHandles: null)
            .Should().ContainSingle("探测失败时宁可多投一条，不可漏掉真实结果");
    }
}