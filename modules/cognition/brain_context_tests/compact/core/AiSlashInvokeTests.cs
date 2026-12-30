namespace Core.Context.Compact;

/// <summary>
/// DSG084 AI 主动斜杠入口关键点：三级开关判定、白名单 fail-closed、影子落账不入队、排队与 FIFO 消费、状态机迁移。
/// </summary>
[Collection("EnvFlags")]
public sealed class AiSlashInvokeTests {
    [Fact]
    public void Allowlist_IsFailClosed_AndContainsCompact() {
        AiSlashAllowlist.IsAllowed("compact").Should().BeTrue();
        AiSlashAllowlist.IsAllowed("/COMPACT").Should().BeTrue();
        AiSlashAllowlist.IsAllowed("exit").Should().BeFalse();
        AiSlashAllowlist.IsAllowed("clear").Should().BeFalse();
        AiSlashAllowlist.IsAllowed("").Should().BeFalse();
    }

    [Fact]
    public async Task Enqueue_Disabled_IsRejectedWithoutQueueing() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["AiSlashInvoke"].Env, "0");
        var fs = CreateFileSystem();
        await using var sut = new AiSlashInvokeQueue(fs);

        var result = await sut.EnqueueAsync(SessionId.From("s1"), "compact", null);

        result.Accepted.Should().BeFalse();
        result.State.Should().Be("Rejected");
        (await sut.DrainAsync(SessionId.From("s1"))).Should().BeEmpty();
        fs.ReadAllText("/test/project/.xxx/logs/ai-slash/ledger.jsonl").Should().Contain("\"state\":\"rejected\"");
    }

    [Fact]
    public async Task Enqueue_Shadow_RecordsLedgerButDoesNotQueue() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["AiSlashInvoke"].Env, "1")
            .Add(flags["AiSlashInvokeShadow"].Env, "1");
        var fs = CreateFileSystem();
        await using var sut = new AiSlashInvokeQueue(fs);

        var result = await sut.EnqueueAsync(SessionId.From("s1"), "compact", null);

        result.Accepted.Should().BeTrue();
        result.Shadowed.Should().BeTrue();
        result.State.Should().Be("ShadowRecorded");
        (await sut.DrainAsync(SessionId.From("s1"))).Should().BeEmpty();
        fs.ReadAllText("/test/project/.xxx/logs/ai-slash/ledger.jsonl").Should().Contain("\"state\":\"shadowrecorded\"");
    }

    [Fact]
    public async Task Enqueue_Allowlisted_QueuesAndDrainIsFifoPerSession() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["AiSlashInvoke"].Env, "1")
            .Add(flags["AiSlashInvokeShadow"].Env, "0")
            .Add(flags["AiSlashInvokeCompact"].Env, "1");
        var fs = CreateFileSystem();
        await using var sut = new AiSlashInvokeQueue(fs);

        var first = await sut.EnqueueAsync(SessionId.From("s1"), "/compact", "聚焦变更");
        var second = await sut.EnqueueAsync(SessionId.From("s1"), "compact", null);
        await sut.EnqueueAsync(SessionId.From("s2"), "compact", null);

        first.Queued.Should().BeTrue();
        second.Queued.Should().BeTrue();
        var drained = await sut.DrainAsync(SessionId.From("s1"));
        drained.Should().HaveCount(2);
        drained[0].Command.Should().Be("compact");
        drained[0].Arguments.Should().Be("聚焦变更");
        drained[1].Arguments.Should().BeEmpty();
        (await sut.DrainAsync(SessionId.From("s1"))).Should().BeEmpty();
        (await sut.DrainAsync(SessionId.From("s2"))).Should().ContainSingle();
    }

    [Fact]
    public async Task Enqueue_FromChildQueueInstance_IsDrainedByLiveSessionQueue() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["AiSlashInvoke"].Env, "1")
            .Add(flags["AiSlashInvokeShadow"].Env, "0")
            .Add(flags["AiSlashInvokeCompact"].Env, "1");
        var fs = CreateFileSystem();
        await using var liveSessionQueue = new AiSlashInvokeQueue(fs);
        await using var childProcessQueue = new AiSlashInvokeQueue(fs);

        var queued = await childProcessQueue.EnqueueAsync(SessionId.From("s-child"), "compact", "子进程投递");

        queued.Queued.Should().BeTrue();
        var drained = await liveSessionQueue.DrainAsync(SessionId.From("s-child"));
        drained.Should().ContainSingle();
        drained[0].Command.Should().Be("compact");
        drained[0].Arguments.Should().Be("子进程投递");
        (await liveSessionQueue.DrainAsync(SessionId.From("s-child"))).Should().BeEmpty();
    }

    [Fact]
    public async Task PendingSpool_PublishesAtomically_AndCleansStaleFiles() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["AiSlashInvoke"].Env, "1")
            .Add(flags["AiSlashInvokeShadow"].Env, "0")
            .Add(flags["AiSlashInvokeCompact"].Env, "1");
        var fs = CreateFileSystem();
        await using var sut = new AiSlashInvokeQueue(fs);

        await sut.EnqueueAsync(SessionId.From("s-orphan"), "compact", null);
        var directory = "/test/project/.xxx/logs/ai-slash/pending/s-orphan";
        fs.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly).Should().ContainSingle();
        fs.GetFiles(directory, "*.tmp", SearchOption.TopDirectoryOnly).Should().BeEmpty();
        sut.CleanupStalePending(DateTime.UtcNow).Should().Be(0);
        sut.CleanupStalePending(DateTime.UtcNow.Add(AiSlashInvokeQueue.StalePendingAge).AddSeconds(1)).Should().Be(1);
        (await sut.DrainAsync(SessionId.From("s-orphan"))).Should().BeEmpty();
    }

    [Fact]
    public async Task Enqueue_NonAllowlisted_IsRejected() {
        var flags = FeatureFlagCatalog.Default.Flags;
        using var env = EnvVarScope.Set(flags["AiSlashInvoke"].Env, "1")
            .Add(flags["AiSlashInvokeShadow"].Env, "0");
        var fs = CreateFileSystem();
        await using var sut = new AiSlashInvokeQueue(fs);

        var result = await sut.EnqueueAsync(SessionId.From("s1"), "exit", null);

        result.Accepted.Should().BeFalse();
        result.State.Should().Be("Rejected");
        (await sut.DrainAsync(SessionId.From("s1"))).Should().BeEmpty();
    }

    [Fact]
    public void StateMachine_QueuedToCompletedAndShadowTerminal() {
        var machine = new AiSlashInvokeStateMachine();
        machine.TryTransitionTo(AiSlashInvokeState.Queued).Should().BeTrue();
        machine.TryTransitionTo(AiSlashInvokeState.Executing).Should().BeTrue();
        machine.TryTransitionTo(AiSlashInvokeState.Completed).Should().BeTrue();
        machine.IsTerminal.Should().BeTrue();
        machine.TryTransitionTo(AiSlashInvokeState.Queued).Should().BeFalse();

        var shadow = new AiSlashInvokeStateMachine();
        shadow.TryTransitionTo(AiSlashInvokeState.ShadowRecorded).Should().BeTrue();
        shadow.IsTerminal.Should().BeTrue();
    }

    private static Testing.Common.Services.InMemoryFileSystem CreateFileSystem() {
        var fs = new Testing.Common.Services.InMemoryFileSystem();
        fs.SetCurrentDirectory("/test/project");
        return fs;
    }
}

