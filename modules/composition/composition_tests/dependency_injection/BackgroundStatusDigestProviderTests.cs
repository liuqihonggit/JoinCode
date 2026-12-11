namespace Core.Tests.DependencyInjection;

/// <summary>
/// BackgroundStatusDigestProvider 测试（ADR 0198）— 四类句柄合并、去重、零句柄 null 摘要与闸门 6 探测。
/// </summary>
public sealed class BackgroundStatusDigestProviderTests {
    [Fact]
    public async Task BuildDigestAsync_WithoutAnyHandle_ReturnsNull() {
        var provider = new BackgroundStatusDigestProvider();

        var digest = await provider.BuildDigestAsync();

        digest.Should().BeNull("零句柄必须零注入，避免每轮递增噪声");
        (await provider.HasRunningHandleAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task BuildDigestAsync_ListsOnlyRunningShellTasks_WithTaskIdAndCommand() {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.ListTasksAsync(It.IsAny<CancellationToken>())).ReturnsAsync([
            ShellTask("local_bash_run01", "dotnet build", TaskState.Running, DateTime.UtcNow.AddMinutes(-3)),
            ShellTask("local_bash_done1", "dotnet test", TaskState.Completed, DateTime.UtcNow.AddMinutes(-9)),
        ]);
        var provider = new BackgroundStatusDigestProvider(shellRegistry: registry.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().Contain("local_bash_run01").And.Contain("dotnet build");
        digest.Should().NotContain("local_bash_done1", "终态任务不是句柄，不应出现在摘要");
        (await provider.HasRunningHandleAsync()).Should().BeTrue();
    }

    [Fact]
    public async Task BuildDigestAsync_DedupesProcessTableEntryAlreadyInRegistry() {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.ListTasksAsync(It.IsAny<CancellationToken>())).ReturnsAsync([
            ShellTask("local_bash_run01", "dotnet build", TaskState.Running, DateTime.UtcNow.AddMinutes(-3)),
        ]);
        var toolMap = new SessionToolMap();
        toolMap.Register(Lifecycle("bash:dotnet build", pid: 4242, backgroundTaskId: "local_bash_run01"));
        toolMap.Register(Lifecycle("bash:sleep 600", pid: 5353));
        var provider = new BackgroundStatusDigestProvider(registry.Object, toolMap);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().NotContain("PID 4242", "已转后台的同一进程由 registry 条目覆盖，不能重复两行");
        digest.Should().Contain("PID 5353", "未转后台的运行中进程同样占着机器，必须列出");
    }

    [Fact]
    public async Task BuildDigestAsync_IncludesManagedToolTasksAndAgents() {
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<string?>())).Returns([
            new ToolTaskSnapshot("tooltask-a1", "web_search", "search", null, DateTimeOffset.UtcNow, ToolTaskStatus.Running, TimeSpan.FromSeconds(40), null, null),
            new ToolTaskSnapshot("tooltask-b2", "code_audit", "code", null, DateTimeOffset.UtcNow, ToolTaskStatus.Completed, TimeSpan.FromMinutes(2), null, null),
        ]);
        var agents = new Mock<IAgentLifecycleManager>();
        agents.Setup(a => a.GetRunningAgentsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([
            new RunningAgentInfo { Id = "agent-sub01", Description = "调研竞品", StartedAt = DateTime.UtcNow.AddMinutes(-5) },
        ]);
        var provider = new BackgroundStatusDigestProvider(toolTaskHost: toolTaskHost.Object, agents: agents.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().Contain("tooltask-a1").And.Contain("web_search");
        digest.Should().NotContain("tooltask-b2", "终态托管任务不是句柄");
        digest.Should().Contain("agent-sub01").And.Contain("子代理");
    }

    [Fact]
    public async Task BuildDigestAsync_CapsEntriesAndFoldsOverflow() {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.ListTasksAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            Enumerable.Range(0, BackgroundStatusDigestProvider.MaxEntries + 2)
                .Select(i => ShellTask($"local_bash_task{i:00}", $"cmd {i}", TaskState.Running, DateTime.UtcNow.AddMinutes(-i)))
                .ToList());
        var provider = new BackgroundStatusDigestProvider(shellRegistry: registry.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().Contain($"其余 2 组省略");
        digest.Should().Contain($"后台还有 {BackgroundStatusDigestProvider.MaxEntries + 2} 项在跑");
    }

    [Fact]
    public async Task BuildDigestAsync_GroupsSameTargetWaitsIntoOneLine() {
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<string?>())).Returns([
            new ToolTaskSnapshot("tooltask-1a2b", "gh_pr_wait", "github", null, DateTimeOffset.UtcNow.AddMinutes(-12), ToolTaskStatus.Running, TimeSpan.FromMinutes(12), null, null) {
                Subject = "等 CI PR#738", WaitKey = "gh_pr_wait:acme/repo#738",
            },
            new ToolTaskSnapshot("tooltask-5e6f", "gh_pr_wait", "github", null, DateTimeOffset.UtcNow.AddMinutes(-3), ToolTaskStatus.Running, TimeSpan.FromMinutes(3), null, null) {
                Subject = "等 CI PR#738", WaitKey = "gh_pr_wait:acme/repo#738",
            },
        ]);
        var provider = new BackgroundStatusDigestProvider(toolTaskHost: toolTaskHost.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        var text = digest ?? string.Empty;
        var waitLines = text.Split('\n').Where(line => line.Contains("PR#738")).ToList();
        waitLines.Should().ContainSingle("同一目标的两路等待必须合并成一行，不能出现两份同文拷贝");
        waitLines[0].Should().Contain("tooltask-1a2b").And.Contain("tooltask-5e6f").And.Contain("同目标 2 路");
        text.Should().Contain("其中 1 路与其它路同目标");
    }

    [Fact]
    public async Task CheckAwaitHandlesAsync_RejectsNamedHandleThatIsNotRunning() {
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<string?>())).Returns([
            new ToolTaskSnapshot("tooltask-1a2b", "gh_pr_wait", "github", null, DateTimeOffset.UtcNow.AddMinutes(-12), ToolTaskStatus.Running, TimeSpan.FromMinutes(12), null, null) {
                Subject = "等 CI PR#738", WaitKey = "gh_pr_wait:acme/repo#738",
            },
        ]);
        var provider = new BackgroundStatusDigestProvider(toolTaskHost: toolTaskHost.Object);

        var check = await provider.CheckAwaitHandlesAsync("等待 tooltask-00000000 完成", null);

        check.AnyRunning.Should().BeTrue();
        check.Unmatched.Should().ContainSingle().Which.Should().Be("tooltask-00000000");
        check.Matched.Should().BeEmpty();
        check.Running.Should().ContainSingle().Which.Handle.Should().Be("tooltask-1a2b");
    }

    [Fact]
    public async Task CheckAwaitHandlesAsync_WithoutNamedHandle_DoesNotReject() {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.ListTasksAsync(It.IsAny<CancellationToken>())).ReturnsAsync([
            ShellTask("local_bash_run01", "dotnet build", TaskState.Running, DateTime.UtcNow.AddMinutes(-3)),
        ]);
        var provider = new BackgroundStatusDigestProvider(shellRegistry: registry.Object);

        var check = await provider.CheckAwaitHandlesAsync("等构建完成", null);

        check.AnyRunning.Should().BeTrue();
        check.Unmatched.Should().BeEmpty("没写句柄时保持旧行为，只校验是否存在任意句柄");
    }

    [Theory]
    [InlineData(0, "0s")]
    [InlineData(59, "59s")]
    [InlineData(65, "1m05s")]
    [InlineData(3725, "1h02m")]
    public void FormatDuration_ShouldUseCompactUnits(int seconds, string expected) {
        BackgroundStatusDigestProvider.FormatDuration(TimeSpan.FromSeconds(seconds)).Should().Be(expected);
    }

    /// <summary>构造一条 shell 后台任务信息 — 只填摘要关心的字段。</summary>
    private static SystemActuatorBackgroundTaskInfo ShellTask(
        string taskId, string command, TaskState status, DateTime createdAt) => new() {
        TaskId = taskId,
        Command = command,
        Status = status,
        CreatedAt = createdAt,
    };

    /// <summary>构造一条进程生命周期条目 — 与 SystemActuatorCommandContext 注册时的形态一致。</summary>
    private static ToolLifecycleInfo Lifecycle(string toolName, int pid, string? backgroundTaskId = null) => new(
        ToolName: toolName,
        ProcessId: pid,
        StartTime: DateTime.UtcNow.AddMinutes(-1),
        TimeoutDuration: TimeSpan.FromMinutes(10),
        WarningThreshold: TimeSpan.FromSeconds(30),
        KillThreshold: TimeSpan.FromMinutes(5)) {
        InstanceId = $"{toolName}#{pid}",
        BackgroundTaskId = backgroundTaskId,
    };
}
