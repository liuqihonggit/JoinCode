namespace Core.Tests.DependencyInjection;

/// <summary>
/// BackgroundStatusDigestProvider 测试（ADR 0198）— 四类句柄合并、去重、零句柄 null 摘要与闸门 6 探测。
/// </summary>
[Collection("tool-task-budget")]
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
            ShellTask(TaskId.From("local_bash_run01"), "dotnet build", TaskState.Running, DateTime.UtcNow.AddMinutes(-3)),
            ShellTask(TaskId.From("local_bash_done1"), "dotnet test", TaskState.Completed, DateTime.UtcNow.AddMinutes(-9)),
        ]);
        var provider = new BackgroundStatusDigestProvider(shellRegistry: registry.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().Contain("local_bash_run01").And.Contain("dotnet build");
        digest.Should().NotContain("local_bash_done1", "终态任务不是句柄，不应出现在摘要");
        digest.Should().NotContain("重复观测", "没有同目标多路时不加决策提示，避免每轮常驻的 token 噪声");
        (await provider.HasRunningHandleAsync()).Should().BeTrue();
    }

    [Fact]
    public async Task BuildDigestAsync_DedupesProcessTableEntryAlreadyInRegistry() {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.ListTasksAsync(It.IsAny<CancellationToken>())).ReturnsAsync([
            ShellTask(TaskId.From("local_bash_run01"), "dotnet build", TaskState.Running, DateTime.UtcNow.AddMinutes(-3)),
        ]);
        var toolMap = new SessionToolMap();
        toolMap.Register(Lifecycle("bash:dotnet_build", pid: 4242, backgroundTaskId: TaskId.From("local_bash_run01")));
        toolMap.Register(Lifecycle("bash:sleep_600", pid: 5353));
        var provider = new BackgroundStatusDigestProvider(registry.Object, toolMap);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().NotContain("PID 4242", "已转后台的同一进程由 registry 条目覆盖，不能重复两行");
        digest.Should().Contain("PID 5353", "未转后台的运行中进程同样占着机器，必须列出");
    }

    [Fact]
    public async Task BuildDigestAsync_IncludesManagedToolTasksAndAgents() {
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([
            new ToolTaskSnapshot(TaskId.From("tooltask-a1"), "web_search", "search", null, DateTimeOffset.UtcNow, ToolTaskStatus.Running, TimeSpan.FromSeconds(40), null, null),
            new ToolTaskSnapshot(TaskId.From("tooltask-b2"), "code_audit", "code", null, DateTimeOffset.UtcNow, ToolTaskStatus.Completed, TimeSpan.FromMinutes(2), null, null),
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

    /// <summary>DSG066 L4 — 正在托管重试的任务行内要显示「重试中第 N 次 + 上次瞬态失败」，避免模型误判卡死而取消/重发。</summary>
    [Fact]
    public async Task BuildDigestAsync_ShowsTransientRetryNoteForRunningManagedTask() {
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([
            new ToolTaskSnapshot(TaskId.From("tooltask-r3t4"), "gh_run_wait", "github", SessionId.From("session-a"), DateTimeOffset.UtcNow, ToolTaskStatus.Running, TimeSpan.FromSeconds(20), null, null) {
                Subject = "Run 12345", WaitKey = "gh_run_wait:acme/repo:12345", Attempt = 2,
                LastRetryError = "Bad Gateway", NextRetryAt = DateTimeOffset.UtcNow.AddSeconds(8),
            },
        ]);
        var provider = new BackgroundStatusDigestProvider(toolTaskHost: toolTaskHost.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().Contain("重试中第2次").And.Contain("Bad Gateway");
    }

    /// <summary>TASK366 — 托管任务已用达到预算 80% 时行内带软提示，给 AI 剩余预算信号。</summary>
    [Fact]
    public async Task BuildDigestAsync_ShowsBudgetNoticeWhenUsageReachesWarnPercent() {
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([
            new ToolTaskSnapshot(TaskId.From("tooltask-b9c1"), "web_search", "search", null, DateTimeOffset.UtcNow, ToolTaskStatus.Running, TimeSpan.FromSeconds(270), null, null),
        ]);
        var provider = new BackgroundStatusDigestProvider(toolTaskHost: toolTaskHost.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().Contain("已用预算 90%").And.Contain("预算 5m00s");
    }

    /// <summary>TASK366 — 超出预算时软提示改为「超出预算」措辞。</summary>
    [Fact]
    public async Task BuildDigestAsync_ShowsOverBudgetNoticeWhenElapsedExceedsBudget() {
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([
            new ToolTaskSnapshot(TaskId.From("tooltask-c7d2"), "web_search", "search", null, DateTimeOffset.UtcNow, ToolTaskStatus.Running, TimeSpan.FromMinutes(6), null, null),
        ]);
        var provider = new BackgroundStatusDigestProvider(toolTaskHost: toolTaskHost.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().Contain("超出预算 5m00s");
    }

    /// <summary>TASK366 — 未到 80% 不注入预算提示（避免每轮常驻噪声）。</summary>
    [Fact]
    public async Task BuildDigestAsync_NoBudgetNoticeBelowWarnPercent() {
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([
            new ToolTaskSnapshot(TaskId.From("tooltask-d3e4"), "web_search", "search", null, DateTimeOffset.UtcNow, ToolTaskStatus.Running, TimeSpan.FromMinutes(1), null, null),
        ]);
        var provider = new BackgroundStatusDigestProvider(toolTaskHost: toolTaskHost.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().NotContain("预算");
    }

    /// <summary>TASK366 — 活跃时钟为零（未接入活跃时钟）时，预算占比退回起跑墙钟，否则软提示永远不出现。</summary>
    [Fact]
    public async Task BuildDigestAsync_ZeroActiveElapsed_FallsBackToWallClockForBudget() {
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([
            new ToolTaskSnapshot(TaskId.From("tooltask-e5f6"), "web_search", "search", null, DateTimeOffset.UtcNow.AddMinutes(-6), ToolTaskStatus.Running, TimeSpan.Zero, null, null),
        ]);
        var provider = new BackgroundStatusDigestProvider(toolTaskHost: toolTaskHost.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().Contain("超出预算 5m00s");
    }

    [Fact]
    public async Task BuildDigestAsync_CapsEntriesAndFoldsOverflow() {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.ListTasksAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            Enumerable.Range(0, BackgroundStatusDigestProvider.MaxEntries + 2)
                .Select(i => ShellTask(TaskId.From($"local_bash_task{i:00}"), $"cmd {i}", TaskState.Running, DateTime.UtcNow.AddMinutes(-i)))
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
        toolTaskHost.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([
            new ToolTaskSnapshot(TaskId.From("tooltask-1a2b"), "gh_pr_wait", "github", null, DateTimeOffset.UtcNow.AddMinutes(-12), ToolTaskStatus.Running, TimeSpan.FromMinutes(12), null, null) {
                Subject = "等 CI PR#738", WaitKey = "gh_pr_wait:acme/repo#738",
            },
            new ToolTaskSnapshot(TaskId.From("tooltask-5e6f"), "gh_pr_wait", "github", null, DateTimeOffset.UtcNow.AddMinutes(-3), ToolTaskStatus.Running, TimeSpan.FromMinutes(3), null, null) {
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
        text.Should().Contain("其中 2 路在等同一目标", "首行必须把'几路在等同一件事'说全，否则读起来像只有一路");
        text.Should().Contain("可关/替/留").And.Contain("重复观测").And.Contain("顶替",
            "摘要的用途是让模型做决策：必须给出关掉/顶替/都留三条路径，而不是只报一个计数");
    }

    [Fact]
    public async Task BuildDigestAsync_MergesParallelProcessesOnSameCommand() {
        var toolMap = new SessionToolMap();
        // 与 SystemActuatorCommandContext 注册同形：命令相同、PID 不同，等待目标在注册时提取
        toolMap.Register(LifecycleForCommand("powershell -NoProfile -Command \"Start-Sleep -Seconds 90\"", pid: 6101));
        toolMap.Register(LifecycleForCommand("powershell -NoProfile -Command \"Start-Sleep -Seconds 90\"", pid: 6102));
        var provider = new BackgroundStatusDigestProvider(toolMap: toolMap);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        var text = digest ?? string.Empty;
        var waitLines = text.Split('\n').Where(line => line.Contains("等 90s")).ToList();
        waitLines.Should().ContainSingle("前台进程表这一路也必须按目标合并，否则同命令两路仍然只能靠时长猜");
        waitLines[0].Should().Contain("PID 6101").And.Contain("PID 6102").And.Contain("同目标 2 路");
        text.Should().Contain("其中 2 路在等同一目标");
    }

    [Fact]
    public async Task BuildDigestAsync_BlankWaitKeys_DoNotMergeDistinctTargets() {
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([
            new ToolTaskSnapshot(TaskId.From("tooltask-aaa1"), "gh_pr_wait", "github", null, DateTimeOffset.UtcNow.AddMinutes(-9), ToolTaskStatus.Running, TimeSpan.FromMinutes(9), null, null) {
                Subject = "等 CI PR#738", WaitKey = " ",
            },
            new ToolTaskSnapshot(TaskId.From("tooltask-bbb2"), "gh_pr_wait", "github", null, DateTimeOffset.UtcNow.AddMinutes(-4), ToolTaskStatus.Running, TimeSpan.FromMinutes(4), null, null) {
                Subject = "等 CI PR#740", WaitKey = "",
            },
        ]);
        var provider = new BackgroundStatusDigestProvider(toolTaskHost: toolTaskHost.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        var text = digest ?? string.Empty;
        text.Split('\n').Where(line => line.Contains("PR#")).Should().HaveCount(2, "空白目标键必须各自成行，不能被当成同一个目标合并");
        text.Should().NotContain("同目标");
    }

    [Fact]
    public async Task BuildDigestAsync_FoldsHandlesBeyondGroupCap() {
        var tasks = Enumerable.Range(0, BackgroundStatusDigestProvider.MaxHandlesPerGroup + 2)
            .Select(i => new ToolTaskSnapshot(TaskId.From($"tooltask-h{i:0000}"), "gh_pr_wait", "github", null,
                DateTimeOffset.UtcNow.AddMinutes(-i), ToolTaskStatus.Running, TimeSpan.FromMinutes(i), null, null) {
                Subject = "等 CI PR#738", WaitKey = "gh_pr_wait:acme/repo#738",
            })
            .ToList();
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<SessionId?>())).Returns(tasks);
        var provider = new BackgroundStatusDigestProvider(toolTaskHost: toolTaskHost.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        var text = digest ?? string.Empty;
        var waitLine = text.Split('\n').Single(line => line.Contains("PR#738"));
        waitLine.Should().Contain($"其余 {tasks.Count - BackgroundStatusDigestProvider.MaxHandlesPerGroup} 路省略");
        // 组内按起跑时间升序，最后发起的被折叠；按句柄出现次数断言更稳
        System.Text.RegularExpressions.Regex.Matches(waitLine, "tooltask-h").Count
            .Should().Be(BackgroundStatusDigestProvider.MaxHandlesPerGroup, "超出单组上限的句柄不再逐条列出，避免一行变成句柄墙");
    }

    [Fact]
    public async Task CheckAwaitHandlesAsync_RejectsNamedHandleThatIsNotRunning() {
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([
            new ToolTaskSnapshot(TaskId.From("tooltask-1a2b"), "gh_pr_wait", "github", null, DateTimeOffset.UtcNow.AddMinutes(-12), ToolTaskStatus.Running, TimeSpan.FromMinutes(12), null, null) {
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
    public async Task CheckAwaitHandlesAsync_MatchesBareBase36HandleFromShellRegistry() {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.ListTasksAsync(It.IsAny<CancellationToken>())).ReturnsAsync([
            ShellTask(TaskId.From("bll9azupt"), "Start-Sleep -Seconds 120", TaskState.Running, DateTime.UtcNow.AddMinutes(-1)),
        ]);
        var provider = new BackgroundStatusDigestProvider(shellRegistry: registry.Object);

        var check = await provider.CheckAwaitHandlesAsync("两路都在等：bll9azupt", null);

        check.Matched.Should().ContainSingle(
            "shell 后台的 TaskId 是裸 base36（bll9azupt），没有可猜的前缀 —— 点名必须按原文命中，否则闸门校验对它完全失效");
        check.Unmatched.Should().BeEmpty();
        check.Matched[0].Handle.Should().Be("bll9azupt");
    }

    [Fact]
    public async Task CheckAwaitHandlesAsync_WithoutNamedHandle_DoesNotReject() {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.ListTasksAsync(It.IsAny<CancellationToken>())).ReturnsAsync([
            ShellTask(TaskId.From("local_bash_run01"), "dotnet build", TaskState.Running, DateTime.UtcNow.AddMinutes(-3)),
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

    [Fact]
    public async Task BuildDigestAsync_IncludesRunningBuildFromQueue() {
        var buildQueue = new Mock<IBuildQueueService>();
        buildQueue.Setup(q => q.GetStatus()).Returns(new BuildQueueStatus {
            PendingCount = 0,
            IsBuilding = true,
            CurrentBuildId = BuildId.From("b-0001"),
            RecentBuilds = [QueueEntry(BuildId.From("b-0001"), "dotnet build modules/mcp/mcp/mcp.csproj", BuildQueueEntryStatus.Building)],
        });
        var provider = new BackgroundStatusDigestProvider(buildQueue: buildQueue.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().Contain("b-0001").And.Contain("mcp.csproj",
            "编译也是后台在跑的东西（DSG059）：提示里必须能看出在编什么、句柄是什么");
        (await provider.HasRunningHandleAsync()).Should().BeTrue("闸门 6 必须能等编译");
    }

    [Fact]
    public async Task BuildDigestAsync_SkipsProcessTableEntryForBuildCommand() {
        var toolMap = new SessionToolMap();
        toolMap.Register(new ToolLifecycleInfo(
            ToolName: ToolName.Parse("Bash"),
            ProcessId: 4242,
            StartTime: DateTime.UtcNow.AddSeconds(-30),
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5)) {
            InstanceId = "Bash#4242",
            Command = "dotnet build modules/mcp/mcp/mcp.csproj",
        });
        var buildQueue = new Mock<IBuildQueueService>();
        buildQueue.Setup(q => q.GetStatus()).Returns(new BuildQueueStatus {
            PendingCount = 0,
            IsBuilding = true,
            CurrentBuildId = BuildId.From("b-0001"),
            RecentBuilds = [QueueEntry(BuildId.From("b-0001"), "dotnet build modules/mcp/mcp/mcp.csproj", BuildQueueEntryStatus.Building)],
        });
        var provider = new BackgroundStatusDigestProvider(toolMap: toolMap, buildQueue: buildQueue.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().Contain("b-0001");
        digest.Should().NotContain("PID 4242",
            "编译进程的身份由队列那条承载，同一进程出现'队列 b-0001'+'PID 4242'两行就是重复观测");
    }

    [Fact]
    public async Task BuildDigestAsync_QueuedBuild_ShowsQueueLabel() {
        var buildQueue = new Mock<IBuildQueueService>();
        buildQueue.Setup(q => q.GetStatus()).Returns(new BuildQueueStatus {
            PendingCount = 1,
            IsBuilding = true,
            CurrentBuildId = BuildId.From("b-0001"),
            RecentBuilds = [
                QueueEntry(BuildId.From("b-0001"), "dotnet build modules/mcp/mcp/mcp.csproj", BuildQueueEntryStatus.Building),
                QueueEntry(BuildId.From("b-0002"), "dotnet build modules/composition/composition/composition.csproj", BuildQueueEntryStatus.Queued),
            ],
        });
        var provider = new BackgroundStatusDigestProvider(buildQueue: buildQueue.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        var text = digest ?? string.Empty;
        text.Should().Contain("b-0001").And.Contain("b-0002");
        text.Split('\n').Should().Contain(line => line.Contains("b-0002") && line.Contains("排队"),
            "排队中的编译要显示'排队'，否则模型会以为两个都在吃 CPU");
    }

    [Fact]
    public async Task BuildDigestAsync_WithBuildEntry_PointsToBuildQueueTools() {
        var buildQueue = new Mock<IBuildQueueService>();
        buildQueue.Setup(q => q.GetStatus()).Returns(new BuildQueueStatus {
            PendingCount = 0,
            IsBuilding = true,
            CurrentBuildId = BuildId.From("b-0001"),
            RecentBuilds = [QueueEntry(BuildId.From("b-0001"), "dotnet build modules/mcp/mcp/mcp.csproj", BuildQueueEntryStatus.Building)],
        });
        var provider = new BackgroundStatusDigestProvider(buildQueue: buildQueue.Object);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        var text = digest ?? string.Empty;
        text.Should().Contain("build_queue_status").And.Contain("build_output",
            "编译任务的身份在编译队列，shell_background_list 看不到它 —— 尾行必须指到能查到东西的工具");
        text.Split('\n').Should().Contain(line => line.Contains("后台还有") && line.Contains("build_queue_status"),
            "首行是模型最先扫到的查看入口，也必须指向编译队列 —— 只断言全文包含会被尾行掩盖");
    }

    [Fact]
    public async Task BuildDigestAsync_WithoutBuildEntry_KeepsLegacyTail() {
        var toolMap = new SessionToolMap();
        toolMap.Register(Lifecycle("Bash", 777));
        var provider = new BackgroundStatusDigestProvider(toolMap: toolMap);

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().NotContain("build_queue_status",
            "没有编译在跑时不该把模型引向编译队列");
        digest.Should().Contain("shell_background_output");
    }

    [Fact]
    public async Task CollectPerceptionAsync_CarriesInspectHintForEachBackgroundSource() {
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.ListTasksAsync(It.IsAny<CancellationToken>())).ReturnsAsync([
            ShellTask(TaskId.From("local_bash_9c8d"), "dotnet build", TaskState.Running, DateTime.UtcNow.AddMinutes(-1)),
        ]);
        var toolMap = new SessionToolMap();
        toolMap.Register(Lifecycle("Bash", 5353));
        var buildQueue = new Mock<IBuildQueueService>();
        buildQueue.Setup(q => q.GetStatus()).Returns(new BuildQueueStatus {
            PendingCount = 0,
            IsBuilding = true,
            CurrentBuildId = BuildId.From("b-0001"),
            RecentBuilds = [QueueEntry(BuildId.From("b-0001"), "dotnet build modules/mcp/mcp/mcp.csproj", BuildQueueEntryStatus.Building)],
        });
        var toolTaskHost = new Mock<IToolTaskHost>();
        toolTaskHost.Setup(h => h.List(It.IsAny<SessionId?>())).Returns([
            new ToolTaskSnapshot(TaskId.From("tooltask-a1"), "web_search", "search", null, DateTimeOffset.UtcNow, ToolTaskStatus.Running, TimeSpan.FromSeconds(40), null, null),
        ]);
        var agents = new Mock<IAgentLifecycleManager>();
        agents.Setup(a => a.GetRunningAgentsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([
            new RunningAgentInfo { Id = "agent-sub01", Description = "调研竞品", StartedAt = DateTime.UtcNow.AddMinutes(-5) },
        ]);
        var provider = new BackgroundStatusDigestProvider(
            shellRegistry: registry.Object, toolMap: toolMap, toolTaskHost: toolTaskHost.Object,
            agents: agents.Object, buildQueue: buildQueue.Object);

        var snapshot = await provider.CollectPerceptionAsync();

        snapshot.Running.Single(h => h.Handle == "local_bash_9c8d").InspectHint
            .Should().Be("shell_background_list / shell_background_output");
        snapshot.Running.Single(h => h.Handle == "b-0001").InspectHint
            .Should().Be("build_queue_status / build_output");
        snapshot.Running.Single(h => h.Handle == "tooltask-a1").InspectHint
            .Should().Be("tool_task_list / tool_task_output");
        snapshot.Running.Single(h => h.Handle == "agent-sub01").InspectHint
            .Should().Be("agent_list / agent_status");
        snapshot.Running.Single(h => h.Handle == "5353").InspectHint
            .Should().BeEmpty("进程表没有稳定查询入口，不能指向查不到它的工具");
    }

    /// <summary>TASK367 — 已结束后台任务的实际运行时长落入预算账本（零运行句柄不注入摘要，但账本仍要记）。</summary>
    [Fact]
    public async Task BuildDigestAsync_RecordsCompletedShellTaskIntoBudgetLedger() {
        var now = DateTime.UtcNow;
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.ListTasksAsync(It.IsAny<CancellationToken>())).ReturnsAsync([
            new SystemActuatorBackgroundTaskInfo {
                TaskId = TaskId.From("local_bash_fin01"),
                Command = "ping -n 12 127.0.0.1",
                Status = TaskState.Completed,
                CreatedAt = now.AddSeconds(-12),
                StartedAt = now.AddSeconds(-12),
                CompletedAt = now,
                ActiveElapsed = TimeSpan.FromSeconds(12),
            },
        ]);
        var ledger = ToolTaskBudgetLedger.InMemory(TimeSpan.FromHours(24));
        var provider = new BackgroundStatusDigestProvider(shellRegistry: registry.Object, budgetLedger: ledger);

        var digest = await provider.BuildDigestAsync();

        digest.Should().BeNull("零运行句柄且无参数错误时摘要仍不注入");
        ledger.TryGetRecord(ToolTaskBudgetLedger.CategoryShell, "local_bash_fin01", out var record).Should().BeTrue();
        record!.ActualMs.Should().Be(12000);
        record.BudgetMs.Should().Be(600000);
        record.Overrun.Should().BeFalse("12s 未超出 shell 默认 10 分钟预算");
    }

    /// <summary>TASK367 — 上次同类超预算后，本次同类运行任务按上次实际耗时校准预算并注明校准依据。</summary>
    [Fact]
    public async Task BuildDigestAsync_CalibratesBudgetFromLastOverrun() {
        var now = DateTime.UtcNow;
        var line = new List<SystemActuatorBackgroundTaskInfo> {
            new() {
                TaskId = TaskId.From("local_bash_over1"),
                Command = "ping -n 12 127.0.0.1",
                Status = TaskState.Completed,
                CreatedAt = now.AddMinutes(-12),
                StartedAt = now.AddMinutes(-12),
                CompletedAt = now,
                ActiveElapsed = TimeSpan.FromMinutes(12),
            },
        };
        var registry = new Mock<ISystemActuatorRegistry>();
        registry.Setup(r => r.ListTasksAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => line);
        var ledger = ToolTaskBudgetLedger.InMemory(TimeSpan.FromHours(24));
        var provider = new BackgroundStatusDigestProvider(shellRegistry: registry.Object, budgetLedger: ledger);

        (await provider.BuildDigestAsync()).Should().BeNull("首轮只有已结束任务：记账但不注入摘要");
        ledger.TryGetLastOverrun(ToolTaskBudgetLedger.CategoryShell, out var overrun).Should().BeTrue("12m 超出 shell 默认 10m 预算，必须记为超预算");
        overrun!.ActualMs.Should().Be(720000);
        overrun.Overrun.Should().BeTrue();

        line.Clear();
        line.Add(new SystemActuatorBackgroundTaskInfo {
            TaskId = TaskId.From("local_bash_run02"),
            Command = "ping -n 40 127.0.0.1",
            Status = TaskState.Running,
            CreatedAt = now.AddMinutes(-11),
            StartedAt = now.AddMinutes(-11),
            ActiveElapsed = TimeSpan.FromMinutes(11),
        });

        var digest = await provider.BuildDigestAsync();

        digest.Should().NotBeNull();
        digest.Should().Contain("local_bash_run02");
        digest.Should().Contain("预算 12m00s").And.Contain("按上次超时 12m00s 校准",
            "上次超预算 12m 后，本次预算按上次实际耗时抬到 12m 并写明依据");
        digest.Should().NotContain("超出预算 10m00s", "校准后不得再按旧的 10m 预算误报超支");
    }

    /// <summary>TASK367 — 参数为负/越界时回退默认，即使没有运行句柄也要把错误提示注入给 AI。</summary>
    [Fact]
    public async Task BuildDigestAsync_InvalidTimeParameter_InjectsConfigErrorWithoutHandles() {
        JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.ResetErrors();
        try {
            JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.DurationMs("ToolTaskBudget.ShellMs", -5000, 600000);
            var provider = new BackgroundStatusDigestProvider();

            var digest = await provider.BuildDigestAsync();

            digest.Should().NotBeNull("零句柄但有参数错误时必须注入提示，避免防护静默失效");
            digest.Should().Contain("参数配置错误").And.Contain("ToolTaskBudget.ShellMs")
                .And.Contain("为负值（-5000ms）").And.Contain("回退默认 600000ms");
        } finally {
            JoinCode.Abstractions.Configuration.FeatureFlags.TimeParameterGuard.ResetErrors();
        }
    }

    /// <summary>构造一条编译队列条目 — 只填摘要关心的字段。</summary>
    private static BuildQueueEntry QueueEntry(BuildId buildId, string command, BuildQueueEntryStatus status) => new() {
        BuildId = buildId,
        Request = new BuildRequest { Command = command, WorkingDirectory = Path.Combine(Path.GetTempPath(), "repo") },
        Status = status,
        StartedAt = status == BuildQueueEntryStatus.Building ? DateTimeOffset.UtcNow.AddSeconds(-30) : null,
    };

    /// <summary>构造一条 shell 后台任务信息 — 只填摘要关心的字段。</summary>
    private static SystemActuatorBackgroundTaskInfo ShellTask(
        TaskId taskId, string command, TaskState status, DateTime createdAt) => new() {
        TaskId = taskId,
        Command = command,
        Status = status,
        CreatedAt = createdAt,
    };

    /// <summary>构造一条进程生命周期条目 — 与 SystemActuatorCommandContext 注册时的形态一致。</summary>
    private static ToolLifecycleInfo Lifecycle(string toolName, int pid, TaskId? backgroundTaskId = null) => new(
        ToolName: ToolName.Parse(toolName),
        ProcessId: pid,
        StartTime: DateTime.UtcNow.AddMinutes(-1),
        TimeoutDuration: TimeSpan.FromMinutes(10),
        WarningThreshold: TimeSpan.FromSeconds(30),
        KillThreshold: TimeSpan.FromMinutes(5)) {
        InstanceId = $"{toolName}#{pid}",
        BackgroundTaskId = backgroundTaskId,
    };

    /// <summary>
    /// 构造一条"按命令注册"的进程条目 — 与生产注册路径同形：等待对象在注册时从命令提取一次。
    /// </summary>
    private static ToolLifecycleInfo LifecycleForCommand(string command, int pid) {
        var toolName = SessionToolMap.BuildToolName(CommandLine.From(command));
        var (subject, waitKey) = WaitTarget.FromCommand(command);
        return new ToolLifecycleInfo(
            ToolName: toolName,
            ProcessId: pid,
            StartTime: DateTime.UtcNow.AddMinutes(-1),
            TimeoutDuration: TimeSpan.FromMinutes(10),
            WarningThreshold: TimeSpan.FromSeconds(30),
            KillThreshold: TimeSpan.FromMinutes(5)) {
            InstanceId = $"{toolName.Value}#{pid}",
            Subject = subject,
            WaitKey = waitKey,
        };
    }
}
