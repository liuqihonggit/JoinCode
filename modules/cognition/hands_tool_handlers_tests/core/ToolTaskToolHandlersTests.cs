namespace Hands.ToolHandlers.Tests.Core;

/// <summary>
/// 后台工具任务句柄面三工具（ADR 0173 P5b-B3）。
/// <para>锁住模型可观测的语义：能等到结果、等不到要如实说"仍在运行"而不是报错、能取消、能按会话过滤。</para>
/// </summary>
public sealed class ToolTaskToolHandlersTests {
    private static ToolResult Text(string value) =>
        new() { Content = [new() { Type = ToolContentType.Text, Text = value }] };

    private static ToolTaskToolHandlers NewHandlers(out ToolTaskHost host) {
        host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        return new ToolTaskToolHandlers(host);
    }

    private static Task<ToolResult> Never(CancellationToken cancellationToken) =>
        Task.Delay(Timeout.Infinite, cancellationToken).ContinueWith(
            _ => Text("never"), TaskContinuationOptions.OnlyOnRanToCompletion);

    [Fact]
    public async Task Output_CompletedTask_ReturnsResultText() {
        var handlers = NewHandlers(out var host);
        var handle = host.Start(
            new ToolTaskStartOptions("github_pr_view", "github", SessionId.From("session-a")),
            _ => Task.FromResult(Text("pr body")));
        await handle.Completion;

        var result = await handlers.ToolTaskOutputAsync(handle.TaskId.Value);

        Assert.False(result.IsError);
        Assert.Contains("已完成", result.GetFirstText(), StringComparison.Ordinal);
        Assert.Contains("pr body", result.GetFirstText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Output_BlockingWithShortTimeout_ReportsStillRunningWithoutError() {
        var handlers = NewHandlers(out var host);
        var handle = host.Start(
            new ToolTaskStartOptions("code_build", "code", SessionId.From("session-a")),
            Never);

        var result = await handlers.ToolTaskOutputAsync(handle.TaskId.Value, block: true, timeout_ms: 40);

        Assert.False(result.IsError);
        Assert.Contains("仍在运行", result.GetFirstText(), StringComparison.Ordinal);
        Assert.Contains(handle.TaskId.Value, result.GetFirstText(), StringComparison.Ordinal);
        host.TryCancel(handle.TaskId);
    }

    [Fact]
    public async Task Output_UnknownTask_ReturnsError() {
        var handlers = NewHandlers(out _);

        var result = await handlers.ToolTaskOutputAsync("tooltask-not-a-real-id");

        Assert.True(result.IsError);
        Assert.Contains("未知 task_id", result.GetFirstText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wait_RunningTask_ReturnsProgressAfterOnePumpWithoutError() {
        var handlers = NewHandlers(out var host);
        var handle = host.Start(
            new ToolTaskStartOptions("code_build", "code", SessionId.From("session-a")),
            Never);

        var result = await handlers.ToolTaskWaitAsync(handle.TaskId.Value, pump_ms: 20);

        Assert.False(result.IsError);
        Assert.Contains("仍在运行", result.GetFirstText(), StringComparison.Ordinal);
        Assert.Contains(handle.TaskId.Value, result.GetFirstText(), StringComparison.Ordinal);
        host.TryCancel(handle.TaskId);
    }

    [Fact]
    public async Task Cancel_RunningTask_TransitionsToCancelled() {
        var handlers = NewHandlers(out var host);
        var handle = host.Start(
            new ToolTaskStartOptions("code_build", "code", SessionId.From("session-a")),
            Never);

        var cancelResult = await handlers.ToolTaskCancelAsync(handle.TaskId.Value);

        Assert.False(cancelResult.IsError);
        Assert.Contains("已取消", cancelResult.GetFirstText(), StringComparison.Ordinal);
        Assert.Equal(ToolTaskStatus.Cancelled, host.TryGet(handle.TaskId)?.Status);
    }

    [Fact]
    public async Task Cancel_CompletedTask_ExplainsInsteadOfFailing() {
        var handlers = NewHandlers(out var host);
        var handle = host.Start(
            new ToolTaskStartOptions("github_pr_view", "github", SessionId.From("session-a")),
            _ => Task.FromResult(Text("done")));
        await handle.Completion;

        var result = await handlers.ToolTaskCancelAsync(handle.TaskId.Value);

        Assert.False(result.IsError);
        Assert.Contains("已是终态", result.GetFirstText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_FiltersBySessionAndReportsEmpty() {
        var handlers = NewHandlers(out var host);
        var a = host.Start(
            new ToolTaskStartOptions("github_pr_view", "github", SessionId.From("session-a")),
            _ => Task.FromResult(Text("ok")));
        await a.Completion;
        var b = host.Start(
            new ToolTaskStartOptions("code_build", "code", SessionId.From("session-b")),
            Never);

        var sessionA = await handlers.ToolTaskListAsync("session-a");
        Assert.Contains(a.TaskId.Value, sessionA.GetFirstText(), StringComparison.Ordinal);
        Assert.DoesNotContain(b.TaskId.Value, sessionA.GetFirstText(), StringComparison.Ordinal);

        var sessionB = await handlers.ToolTaskListAsync("session-b");
        Assert.Contains(b.TaskId.Value, sessionB.GetFirstText(), StringComparison.Ordinal);
        Assert.DoesNotContain(a.TaskId.Value, sessionB.GetFirstText(), StringComparison.Ordinal);

        var empty = await handlers.ToolTaskListAsync("session-none");
        Assert.Contains("当前没有后台工具任务", empty.GetFirstText(), StringComparison.Ordinal);

        host.TryCancel(b.TaskId);
    }

    /// <summary>
    /// 列表里的状态词必须与 <c>shell_background_list</c> / GUI 面板同一套（小写 running/completed/failed/killed）。
    /// <para>原实现直接输出枚举名（<c>Completed</c> / <c>Abandoned</c>），同一条任务在两个视图里叫两个名字，
    /// 模型对不上号时最自然的反应就是再发起一次。</para>
    /// </summary>
    [Fact]
    public async Task List_UsesSameStatusWordsAsPanel() {
        var handlers = NewHandlers(out var host);
        var done = host.Start(
            new ToolTaskStartOptions("github_pr_view", "github", SessionId.From("session-words")),
            _ => Task.FromResult(Text("ok")));
        await done.Completion;
        var running = host.Start(
            new ToolTaskStartOptions("code_build", "code", SessionId.From("session-words")),
            Never);

        var text = (await handlers.ToolTaskListAsync("session-words")).GetFirstText();

        Assert.Contains("completed", text, StringComparison.Ordinal);
        Assert.Contains("running", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Completed", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Running", text, StringComparison.Ordinal);
        host.TryCancel(running.TaskId);
    }

    /// <summary>
    /// Abandoned（宿主退出、结果无人接收）不能被说成"仍在运行"。
    /// <para>那样模型会一直 <c>tool_task_output</c> 轮询一个永远不会有结果的句柄 —— 等多久都不会有输出，
    /// 但也不会报错，是最难自查的一种卡住。</para>
    /// </summary>
    [Fact]
    public async Task Output_AbandonedTask_SaysNoResultWillCome() {
        var snapshot = new ToolTaskSnapshot(
            TaskId.From("tooltask-dead"), "code_build", "code", SessionId.From("session-a"),
            DateTimeOffset.UnixEpoch, ToolTaskStatus.Abandoned, TimeSpan.FromSeconds(3), null, null);
        var handlers = new ToolTaskToolHandlers(new StubHost(snapshot));

        var result = await handlers.ToolTaskOutputAsync(snapshot.TaskId.Value);

        Assert.True(result.IsError);
        Assert.Contains("已放弃", result.GetFirstText(), StringComparison.Ordinal);
        Assert.DoesNotContain("仍在运行", result.GetFirstText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListAndRunning_ExposeWatchdogHealthTicketAndRecovery() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        var handle = host.Start(new ToolTaskStartOptions("code_build", "code", SessionId.From("session-a")), Never);
        var monitor = new FakeWatchdogMonitor(handle.TaskId);
        var handlers = new ToolTaskToolHandlers(host, monitor);

        var list = await handlers.ToolTaskListAsync("session-a");
        var output = await handlers.ToolTaskOutputAsync(handle.TaskId.Value);

        var listText = list.GetFirstText();
        Assert.Contains("health=escalated", listText, StringComparison.Ordinal);
        Assert.Contains("ticket=escalation:", listText, StringComparison.Ordinal);
        Assert.Contains("awaiting_confirmation", listText, StringComparison.Ordinal);
        Assert.Contains("auto-recovery=skipped", listText, StringComparison.Ordinal);
        Assert.DoesNotContain("Escalated", listText, StringComparison.Ordinal);
        var outputText = output.GetFirstText();
        Assert.Contains("看门狗：健康态=escalated", outputText, StringComparison.Ordinal);
        Assert.Contains("恢复建议=Cancel", outputText, StringComparison.Ordinal);
        host.TryCancel(handle.TaskId);
    }

    [Fact]
    public async Task WaitAndCancel_ConfirmEscalationTicketActions() {
        var host = new ToolTaskHost(new Infrastructure.Time.FakeClockService());
        var handle = host.Start(new ToolTaskStartOptions("code_build", "code", SessionId.From("session-a")), Never);
        var monitor = new FakeWatchdogMonitor(handle.TaskId);
        var handlers = new ToolTaskToolHandlers(host, monitor);

        await handlers.ToolTaskWaitAsync(handle.TaskId.Value, pump_ms: 10);
        await handlers.ToolTaskCancelAsync(handle.TaskId.Value);

        Assert.Equal(["wait", "cancel"], monitor.ConfirmedActions);
    }

    /// <summary>DSG066 L3/L5 — 重试中的任务在 Running 文本与 tool_task_list 行内都要暴露尝试次数/上次错误/下次重试。</summary>
    [Fact]
    public async Task OutputAndList_RunningTaskWithRetry_ExposeRetryDetails() {
        var snapshot = new ToolTaskSnapshot(
            TaskId.From("tooltask-retry"), "gh_run_wait", "github", SessionId.From("session-a"),
            DateTimeOffset.UnixEpoch, ToolTaskStatus.Running, TimeSpan.FromSeconds(130), null, null) {
            Subject = "Run 12345",
            Attempt = 2,
            LastRetryError = "Bad Gateway",
            NextRetryAt = DateTimeOffset.UtcNow.AddSeconds(8),
        };
        var handlers = new ToolTaskToolHandlers(new StubHost(snapshot));

        var running = await handlers.ToolTaskOutputAsync(snapshot.TaskId.Value);
        var list = await handlers.ToolTaskListAsync("session-a");

        var runningText = running.GetFirstText();
        Assert.False(running.IsError);
        Assert.Contains("第 2 次尝试", runningText, StringComparison.Ordinal);
        Assert.Contains("正在按退避等待下一次尝试", runningText, StringComparison.Ordinal);
        Assert.Contains("Bad Gateway", runningText, StringComparison.Ordinal);
        Assert.Contains("终态前不要重发同一调用", runningText, StringComparison.Ordinal);

        var listText = list.GetFirstText();
        Assert.Contains("attempt=2", listText, StringComparison.Ordinal);
        Assert.Contains("last_retry_error=Bad Gateway", listText, StringComparison.Ordinal);
        Assert.Contains("next_retry=", listText, StringComparison.Ordinal);
    }

    /// <summary>DSG066 L3 — 完成回灌 XML 在重试过时标注 attempts/retried，正文说明已自动重试次数。</summary>
    [Fact]
    public void ToolTaskCompleted_WithAttempts_AnnotatesRetried() {
        var retried = BackgroundEventTexts.ToolTaskCompleted(
            "gh_run_wait", TaskId.From("tooltask-abc"), TimeSpan.FromSeconds(310), "ok", false, attempts: 2);
        var single = BackgroundEventTexts.ToolTaskCompleted(
            "gh_run_wait", TaskId.From("tooltask-abc"), TimeSpan.FromSeconds(1), "ok", false);

        Assert.Contains("attempts=\"2\" retried=\"true\"", retried, StringComparison.Ordinal);
        Assert.Contains("已自动重试 1 次后得到", retried, StringComparison.Ordinal);
        Assert.DoesNotContain("attempts=", single, StringComparison.Ordinal);
        Assert.DoesNotContain("已自动重试", single, StringComparison.Ordinal);
    }

    /// <summary>看门狗监控替身 — 固定返回升级票据并记录工具面确认动作。</summary>
    private sealed class FakeWatchdogMonitor(TaskId taskId) : IToolTaskWatchdogMonitor {
        public List<string> ConfirmedActions { get; } = [];

        public ToolTaskWatchdogStatus? TryGetStatus(TaskId id) =>
            id == taskId
                ? new ToolTaskWatchdogStatus(taskId, ToolTaskHealthState.Escalated, "Cancel",
                    new ToolTaskEscalationTicket(TicketId.From($"escalation:{taskId}"), taskId,
                        ToolTaskEscalationState.AwaitingConfirmation, null, DateTimeOffset.UnixEpoch),
                    "auto-recovery=skipped")
                : null;

        public IReadOnlyList<ToolTaskWatchdogStatus> ListStatuses(SessionId? sessionId = null) =>
            TryGetStatus(taskId) is { } status ? [status] : [];

        public ToolTaskEscalationTicket? TryGetTicket(TaskId id) => TryGetStatus(id)?.Ticket;

        public bool TryConfirmTicket(TaskId id, string action) {
            if (id != taskId)
                return false;
            ConfirmedActions.Add(action);
            return true;
        }

        public void ClearSession(SessionId sessionId) { }
    }

    /// <summary>只回放一份固定快照的宿主替身 — 用于构造真实宿主不会产生的终态（如 Abandoned）。</summary>
    private sealed class StubHost(ToolTaskSnapshot snapshot) : IToolTaskHost {
        public ToolTaskHandle Start(ToolTaskStartOptions options, Func<CancellationToken, Task<ToolResult>> execute) =>
            throw new NotSupportedException("替身不执行任务");

        public ToolTaskSnapshot? TryGet(TaskId taskId) =>
            taskId == snapshot.TaskId ? snapshot : null;

        public Task<ToolResult>? TryGetCompletion(TaskId taskId) => null;

        public IReadOnlyList<ToolTaskSnapshot> List(SessionId? sessionId = null, AgentId? agentId = null) => [snapshot];

        public bool TryFindRunningByWaitKey(SessionId? sessionId, string matchKey, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ToolTaskSnapshot? task) {
            task = snapshot.Status == ToolTaskStatus.Running
                && string.Equals(snapshot.WaitKey, matchKey, StringComparison.Ordinal)
                && (sessionId is null || snapshot.SessionId == sessionId)
                ? snapshot
                : null;
            return task is not null;
        }

        public bool TryCancel(TaskId taskId) => false;

        public ToolTaskHandle? TryRestart(TaskId taskId) => null;

        public int CancelSession(SessionId sessionId) => 0;

        public int CancelByAgent(AgentId agentId) => 0;
    }
}
