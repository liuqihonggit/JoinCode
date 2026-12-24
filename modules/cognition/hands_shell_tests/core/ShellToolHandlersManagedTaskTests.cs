namespace Hands.Shell.Tests.Core;

/// <summary>
/// list 视图补齐托管任务（ADR 0173 / 0172「统一 list 视图」）—— 托管任务既不在 registry 也不在进程面，
/// 不给主代理看到就等于"消失了"，它会重复发起同一个长跑调用
/// </summary>
public sealed class ShellToolHandlersManagedTaskTests {
    [Fact]
    public void FormatManagedToolTasksSection_NoTasks_SkipsSection() {
        ShellToolHandlers.FormatManagedToolTasksSection(null).Should().BeEmpty();
        ShellToolHandlers.FormatManagedToolTasksSection([]).Should().BeEmpty();
    }

    /// <summary>运行中的任务必须带句柄 + 状态 + 耗时：只有工具名的话，主代理拿不到能查能停的 id</summary>
    [Fact]
    public void FormatManagedToolTasksSection_RunningTask_CarriesHandleStatusElapsed() {
        var text = ShellToolHandlers.FormatManagedToolTasksSection([
            Task(TaskId.From("tooltask-abc123def456"), "bash", ToolTaskStatus.Running, TimeSpan.FromSeconds(42)),
        ]);

        text.Should().Contain("Managed tool tasks (1)");
        text.Should().Contain("[tooltask-abc123def456]");
        text.Should().Contain("bash");
        text.Should().Contain("running");
        text.Should().Contain("42s");
    }

    /// <summary>状态词与 GUI 面板同一套：取消/丢弃都叫 killed，主代理与用户看到的是同一个词</summary>
    [Theory]
    [InlineData(ToolTaskStatus.Completed, "completed")]
    [InlineData(ToolTaskStatus.Failed, "failed")]
    [InlineData(ToolTaskStatus.Cancelled, "killed")]
    [InlineData(ToolTaskStatus.Abandoned, "killed")]
    public void FormatManagedToolTasksSection_UsesPanelStatusWords(ToolTaskStatus status, string expected) {
        ShellToolHandlers.FormatManagedToolTasksSection([Task(TaskId.From("tooltask-1"), "gh_run_wait", status, TimeSpan.FromSeconds(5))])
            .Should().Contain(expected);
    }

    /// <summary>失败原因要带出来，否则主代理只知道"失败了"，还得再查一次</summary>
    [Fact]
    public void FormatManagedToolTasksSection_FailedTask_ShowsError() {
        var text = ShellToolHandlers.FormatManagedToolTasksSection([
            Task(TaskId.From("tooltask-1"), "codegen", ToolTaskStatus.Failed, TimeSpan.FromSeconds(3), error: "exit code 1"),
        ]);

        text.Should().Contain("failed");
        text.Should().Contain("exit code 1");
    }

    /// <summary>运行中的排在前面：这一节回答"现在有什么在占着机器"，已结束的不该挤掉正在跑的</summary>
    [Fact]
    public void FormatManagedToolTasksSection_RunningBeforeFinished() {
        var now = DateTimeOffset.UtcNow;
        var text = ShellToolHandlers.FormatManagedToolTasksSection([
            Task(TaskId.From("tooltask-finished"), "ls", ToolTaskStatus.Completed, TimeSpan.FromSeconds(1), startedAt: now),
            Task(TaskId.From("tooltask-running"), "dotnet", ToolTaskStatus.Running, TimeSpan.FromSeconds(9), startedAt: now.AddSeconds(-30)),
        ]);

        text.IndexOf("tooltask-running", StringComparison.Ordinal)
            .Should().BeLessThan(text.IndexOf("tooltask-finished", StringComparison.Ordinal));
    }

    /// <summary>长会话里终态条目会越攒越多 —— 超出上限要给总数，不能悄悄截断</summary>
    [Fact]
    public void FormatManagedToolTasksSection_CapsListedTasks() {
        var tasks = Enumerable.Range(0, ShellToolHandlers.MaxManagedTasksListed + 3)
            .Select(index => Task(TaskId.From($"tooltask-{index:D2}"), "bash", ToolTaskStatus.Completed, TimeSpan.FromSeconds(1)))
            .ToArray();

        var text = ShellToolHandlers.FormatManagedToolTasksSection(tasks);

        text.Should().Contain($"Managed tool tasks ({tasks.Length})");
        text.Should().Contain("其余 3 个");
    }

    private static ToolTaskSnapshot Task(
        TaskId taskId, string toolName, ToolTaskStatus status, TimeSpan elapsed,
        string? error = null, DateTimeOffset? startedAt = null) =>
        new(taskId, toolName, "shell", SessionId.From("session-1"), startedAt ?? DateTimeOffset.UtcNow, status, elapsed, null, error);
}
