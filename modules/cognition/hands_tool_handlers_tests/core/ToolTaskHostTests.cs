namespace Hands.ToolHandlers.Tests.Core;

/// <summary>
/// 工具任务宿主契约（ADR 0173 P5b-B2）。
/// <para>锁住四件事：终态被记录、取消真的能停住执行体、会话收尾只影响本会话、未知句柄不炸。</para>
/// </summary>
public sealed class ToolTaskHostTests {
    private static ToolResult Text(string value) =>
        new() { Content = [new() { Type = ToolContentType.Text, Text = value }] };

    [Fact]
    public async Task Snapshot_ActiveClock_SeparatesSleepFromElapsed() {
        var clock = new ManualActiveRuntimeClock();
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService(), runtimeClock: clock);
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var handle = host.Start(
            new ToolTaskStartOptions("shell_bash", "shell", SessionId.From("session-a")),
            async _ => {
                started.TrySetResult(true);
                await finish.Task;
                return Text("done");
            });
        await started.Task;

        clock.AdvanceBy(TimeSpan.FromSeconds(5));
        clock.SimulateSuspend(TimeSpan.FromHours(3));
        clock.AdvanceBy(TimeSpan.FromSeconds(6));

        var running = Assert.IsType<ToolTaskSnapshot>(host.TryGet(handle.TaskId));
        Assert.Equal(TimeSpan.FromSeconds(11), running.Elapsed);
        Assert.Equal(TimeSpan.FromHours(3), running.Suspended);

        finish.TrySetResult(true);
        await handle.Completion;
        clock.AdvanceBy(TimeSpan.FromMinutes(10));

        var completed = Assert.IsType<ToolTaskSnapshot>(host.TryGet(handle.TaskId));
        Assert.Equal(TimeSpan.FromSeconds(11), completed.Elapsed);
        Assert.Equal(TimeSpan.FromHours(3), completed.Suspended);
    }

    [Fact]
    public async Task Start_CompletedTask_ReturnsResultAndCompletedSnapshot() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());

        var handle = host.Start(
            new ToolTaskStartOptions("github_pr_view", "github", SessionId.From("session-a")),
            _ => Task.FromResult(Text("ok")));

        var result = await handle.Completion;

        Assert.Equal("ok", result.GetFirstText());
        Assert.False(result.IsError);
        var snapshot = Assert.IsType<ToolTaskSnapshot>(host.TryGet(handle.TaskId));
        Assert.Equal(ToolTaskStatus.Completed, snapshot.Status);
        Assert.Equal("github_pr_view", snapshot.ToolName);
        Assert.Equal("github", snapshot.GroupId);
        Assert.NotNull(snapshot.SessionId);
        Assert.Equal(SessionId.From("session-a"), snapshot.SessionId!.Value);
        Assert.Same(result, snapshot.Result);
    }

    [Fact]
    public async Task Start_ProgressSink_UpdatesSnapshotHeartbeat() {
        var sink = new ToolTaskProgressSink();
        var completion = new TaskCompletionSource<ToolResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        var handle = host.Start(
            new ToolTaskStartOptions("write", "file", SessionId.From("session-a"), ProgressSink: sink),
            _ => completion.Task);

        sink.Report(new ToolProgressData {
            ProgressType = "write_progress",
            ToolUseId = ToolUseId.From("call-1"),
            Message = "已写入 50%",
        });
        var snapshot = host.TryGet(handle.TaskId);

        Assert.NotNull(snapshot);
        Assert.NotNull(snapshot.LastProgressAt);
        Assert.Equal("已写入 50%", snapshot.ProgressMessage);

        completion.SetResult(Text("done"));
        await handle.Completion;
    }

    [Fact]
    public async Task Start_WithExternalLifecycle_CompletesSameInstance() {
        var lifecycle = new ToolCallLifecycle();
        lifecycle.Admit(ToolCallOperation.AdmitOffloaded);
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());

        var handle = host.Start(
            new ToolTaskStartOptions("web_fetch", "web", SessionId.From("session-a"), Lifecycle: lifecycle),
            _ => Task.FromResult(Text("ok")));
        await handle.Completion;

        Assert.Equal(ToolCallPhase.Completed, lifecycle.Phase);
        Assert.True(lifecycle.IsTerminal);
    }

    [Fact]
    public async Task Start_ThrowingTask_ReturnsErrorResultAndFailedSnapshot() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());

        var handle = host.Start(
            new ToolTaskStartOptions("media_voice_transcribe", "media", SessionId.From("session-a")),
            _ => throw new InvalidOperationException("模型不可用"));

        var result = await handle.Completion;

        Assert.True(result.IsError);
        Assert.Contains("模型不可用", result.GetFirstText(), StringComparison.Ordinal);
        var snapshot = Assert.IsType<ToolTaskSnapshot>(host.TryGet(handle.TaskId));
        Assert.Equal(ToolTaskStatus.Failed, snapshot.Status);
        Assert.Equal("模型不可用", snapshot.Error);
    }

    [Fact]
    public async Task TryCancel_RunningTask_StopsExecutionAndRecordsCancelled() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var handle = host.Start(
            new ToolTaskStartOptions("shell_bash", "shell", SessionId.From("session-a")),
            async cancellationToken => {
                started.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return Text("不应到达");
            });

        await started.Task;
        Assert.True(host.TryCancel(handle.TaskId));

        var result = await handle.Completion;
        Assert.True(result.IsError);
        var snapshot = Assert.IsType<ToolTaskSnapshot>(host.TryGet(handle.TaskId));
        Assert.Equal(ToolTaskStatus.Cancelled, snapshot.Status);
    }

    [Fact]
    public async Task TryCancel_AfterTerminal_ReturnsFalse() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        var handle = host.Start(new ToolTaskStartOptions("web_fetch", "web", SessionId.From("s")), _ => Task.FromResult(Text("done")));
        await handle.Completion;

        Assert.False(host.TryCancel(handle.TaskId));
        Assert.False(host.TryCancel(TaskId.From("tooltask-unknown")));
    }

    [Fact]
    public async Task List_FiltersBySession() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        var first = host.Start(new ToolTaskStartOptions("a", "web", SessionId.From("s1")), _ => Task.FromResult(Text("a")));
        var second = host.Start(new ToolTaskStartOptions("b", "web", SessionId.From("s2")), _ => Task.FromResult(Text("b")));
        await Task.WhenAll(first.Completion, second.Completion);

        Assert.Single(host.List(SessionId.From("s1")));
        Assert.Single(host.List(SessionId.From("s2")));
        Assert.Equal(2, host.List(null).Count);
        Assert.Equal(2, host.List().Count);
    }

    [Fact]
    public async Task CancelSession_CancelsOnlyThatSessionAndClearsEntries() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var otherStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var doomed = host.Start(
            new ToolTaskStartOptions("shell_bash", "shell", SessionId.From("s1")),
            async cancellationToken => {
                started.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return Text("不应到达");
            });
        var survivor = host.Start(
            new ToolTaskStartOptions("shell_bash", "shell", SessionId.From("s2")),
            async cancellationToken => {
                otherStarted.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return Text("不应到达");
            });

        await Task.WhenAll(started.Task, otherStarted.Task);

        Assert.Equal(1, host.CancelSession(SessionId.From("s1")));
        _ = await doomed.Completion;

        // s1 的条目被清表：不会再出现在列表里，也不会查出快照。
        Assert.Empty(host.List(SessionId.From("s1")));
        Assert.Null(host.TryGet(doomed.TaskId));
        // s2 的任务仍在跑，不受影响。
        Assert.Single(host.List(SessionId.From("s2")));
        Assert.True(host.TryCancel(survivor.TaskId));
        _ = await survivor.Completion;
    }

    [Fact]
    public async Task CancelByAgent_CancelsOnlyOwnedRunningTasks_AndFiltersListByAgent() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        var startedA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var startedB = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var doomed = host.Start(
            new ToolTaskStartOptions("shell_bash", "shell", SessionId.From("session-a"), OwnerAgentId: AgentId.From("agent-a"), Bot: "code"),
            async cancellationToken => {
                startedA.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return Text("不应到达");
            });
        var survivor = host.Start(
            new ToolTaskStartOptions("shell_bash", "shell", SessionId.From("session-a"), OwnerAgentId: AgentId.From("agent-b"), Bot: "explore"),
            async cancellationToken => {
                startedB.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return Text("不应到达");
            });
        await Task.WhenAll(startedA.Task, startedB.Task);

        var ownedSnapshot = Assert.IsType<ToolTaskSnapshot>(host.TryGet(doomed.TaskId));
        Assert.Equal(AgentId.From("agent-a"), ownedSnapshot.OwnerAgentId);
        Assert.Equal("code", ownedSnapshot.Bot);
        Assert.Equal(2, host.List(SessionId.From("session-a")).Count);
        Assert.Single(host.List(agentId: AgentId.From("agent-a")));
        Assert.Single(host.List(SessionId.From("session-a"), AgentId.From("agent-b")));

        Assert.Equal(1, host.CancelByAgent(AgentId.From("agent-a")));
        Assert.Equal(0, host.CancelByAgent(AgentId.From("agent-a")));
        _ = await doomed.Completion;

        // 被释放 bot 的条目清表；其它 bot 同会话的任务不受影响。
        Assert.Null(host.TryGet(doomed.TaskId));
        Assert.Empty(host.List(agentId: AgentId.From("agent-a")));
        Assert.Single(host.List(agentId: AgentId.From("agent-b")));
        var survivorSnapshot = host.TryGet(survivor.TaskId);
        Assert.NotNull(survivorSnapshot);
        Assert.Equal(ToolTaskStatus.Running, survivorSnapshot.Status);
        Assert.True(host.TryCancel(survivor.TaskId));
        _ = await survivor.Completion;
    }

    [Fact]
    public async Task CancelByAgent_SkipsTerminalEntriesButStillRemovesThem() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        var completed = host.Start(
            new ToolTaskStartOptions("read_file", "file", SessionId.From("session-a"), OwnerAgentId: AgentId.From("agent-a"), Bot: "code"),
            _ => Task.FromResult(Text("done")));
        await completed.Completion;

        Assert.Equal(0, host.CancelByAgent(AgentId.From("agent-a")));
        Assert.Null(host.TryGet(completed.TaskId));
        Assert.Empty(host.List(agentId: AgentId.From("agent-a")));
    }

    [Fact]
    public async Task TryRestart_RunningTask_CancelsOldAndStartsNewAttempt() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        var attempts = 0;
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = host.Start(
            new ToolTaskStartOptions("read_file", "file", SessionId.From("session-a")),
            async cancellationToken => {
                if (Interlocked.Increment(ref attempts) == 1) {
                    started.TrySetResult(true);
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                    return Text("不应到达");
                }
                return Text("restarted-ok");
            });
        await started.Task;

        var restarted = host.TryRestart(handle.TaskId);

        Assert.NotNull(restarted);
        Assert.NotEqual(handle.TaskId, restarted.TaskId);
        var result = await restarted.Completion;
        Assert.Equal("restarted-ok", result.GetFirstText());
        var oldSnapshot = Assert.IsType<ToolTaskSnapshot>(host.TryGet(handle.TaskId));
        Assert.Equal(ToolTaskStatus.Cancelled, oldSnapshot.Status);
        Assert.Equal(1, oldSnapshot.Attempt);
        var newSnapshot = Assert.IsType<ToolTaskSnapshot>(host.TryGet(restarted.TaskId));
        Assert.Equal(ToolTaskStatus.Completed, newSnapshot.Status);
        Assert.Equal(2, newSnapshot.Attempt);
    }

    [Fact]
    public async Task TryRestart_TerminalOrUnknown_ReturnsNull() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        var handle = host.Start(new ToolTaskStartOptions("read_file", "file", SessionId.From("session-a")), _ => Task.FromResult(Text("ok")));
        await handle.Completion;

        Assert.Null(host.TryRestart(handle.TaskId));
        Assert.Null(host.TryRestart(TaskId.From("tooltask-unknown")));
        Assert.Null(host.TryRestart(TaskId.From(" ")));
    }

    [Fact]
    public void TryGet_UnknownOrBlankId_ReturnsNull() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());

        Assert.Null(host.TryGet(TaskId.From("tooltask-missing")));
        Assert.Null(host.TryGet(TaskId.From("  ")));
    }
}

