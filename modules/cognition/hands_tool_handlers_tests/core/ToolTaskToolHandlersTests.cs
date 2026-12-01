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
            new ToolTaskStartOptions("github_pr_view", "github", "session-a"),
            _ => Task.FromResult(Text("pr body")));

        var result = await handlers.ToolTaskOutputAsync(handle.TaskId);

        Assert.False(result.IsError);
        Assert.Contains("已完成", result.GetFirstText(), StringComparison.Ordinal);
        Assert.Contains("pr body", result.GetFirstText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Output_BlockingWithShortTimeout_ReportsStillRunningWithoutError() {
        var handlers = NewHandlers(out var host);
        var handle = host.Start(
            new ToolTaskStartOptions("code_build", "code", "session-a"),
            Never);

        var result = await handlers.ToolTaskOutputAsync(handle.TaskId, block: true, timeout_ms: 40);

        Assert.False(result.IsError);
        Assert.Contains("仍在运行", result.GetFirstText(), StringComparison.Ordinal);
        Assert.Contains(handle.TaskId, result.GetFirstText(), StringComparison.Ordinal);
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
    public async Task Cancel_RunningTask_TransitionsToCancelled() {
        var handlers = NewHandlers(out var host);
        var handle = host.Start(
            new ToolTaskStartOptions("code_build", "code", "session-a"),
            Never);

        var cancelResult = await handlers.ToolTaskCancelAsync(handle.TaskId);

        Assert.False(cancelResult.IsError);
        Assert.Contains("已取消", cancelResult.GetFirstText(), StringComparison.Ordinal);
        Assert.Equal(ToolTaskStatus.Cancelled, host.TryGet(handle.TaskId)?.Status);
    }

    [Fact]
    public async Task Cancel_CompletedTask_ExplainsInsteadOfFailing() {
        var handlers = NewHandlers(out var host);
        var handle = host.Start(
            new ToolTaskStartOptions("github_pr_view", "github", "session-a"),
            _ => Task.FromResult(Text("done")));
        await handle.Completion;

        var result = await handlers.ToolTaskCancelAsync(handle.TaskId);

        Assert.False(result.IsError);
        Assert.Contains("已是终态", result.GetFirstText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_FiltersBySessionAndReportsEmpty() {
        var handlers = NewHandlers(out var host);
        var a = host.Start(
            new ToolTaskStartOptions("github_pr_view", "github", "session-a"),
            _ => Task.FromResult(Text("ok")));
        await a.Completion;
        var b = host.Start(
            new ToolTaskStartOptions("code_build", "code", "session-b"),
            Never);

        var sessionA = await handlers.ToolTaskListAsync("session-a");
        Assert.Contains(a.TaskId, sessionA.GetFirstText(), StringComparison.Ordinal);
        Assert.DoesNotContain(b.TaskId, sessionA.GetFirstText(), StringComparison.Ordinal);

        var sessionB = await handlers.ToolTaskListAsync("session-b");
        Assert.Contains(b.TaskId, sessionB.GetFirstText(), StringComparison.Ordinal);
        Assert.DoesNotContain(a.TaskId, sessionB.GetFirstText(), StringComparison.Ordinal);

        var empty = await handlers.ToolTaskListAsync("session-none");
        Assert.Contains("当前没有后台工具任务", empty.GetFirstText(), StringComparison.Ordinal);

        host.TryCancel(b.TaskId);
    }
}
