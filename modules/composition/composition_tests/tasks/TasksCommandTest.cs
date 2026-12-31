namespace Composition.Tests.Commands;

/// <summary>
/// /tasks 命令单元测试 — 覆盖 create/update 的选项解析与校验边界。
/// <para>重点守住三类曾出现的问题：非法枚举被回执成成功、选项缺值被拼进标题、无有效变更却报更新成功。</para>
/// </summary>
[Collection("command-output")]
public sealed class TasksCommandTest {
    private static (TasksCommand Command, ChatCommandContext Context, Mock<ITaskService> TaskService) Arrange(string arguments) {
        var taskService = new Mock<ITaskService>();
        var services = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = new ServiceCollection().BuildServiceProvider(),
            TaskService = taskService.Object,
        };
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new TasksCommand(), context, taskService);
    }

    [Fact]
    public async Task HelpFlag_ShowsUsageAndOperationsWithoutUnknownActionError() {
        var (cmd, context, _) = Arrange("--help");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("用法: /tasks");
        output.Should().Contain("可用操作: list, kill <id>, detail <id>, create, update <id>, complete <id>, todo");
        output.Should().NotContain("未知操作: --help");
    }

    [Fact]
    public async Task Create_HelpFlag_ShowsUsageInsteadOfUnknownOption() {
        var (cmd, context, taskService) = Arrange("create --help");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("用法: /tasks create <标题>");
        output.Should().NotContain("未知选项: --help");
        taskService.Verify(s => s.CreateTaskAsync(
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<DateTime?>(),
            It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Update_HelpFlag_ShowsUsageWithoutCallingService() {
        var (cmd, context, taskService) = Arrange("update --help");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("用法: /tasks update");
        taskService.Verify(s => s.UpdateTaskAsync(
            It.IsAny<UpdateTaskRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task List_ExplicitAlias_ShowsNoRunningTasks() {
        var (cmd, context, _) = Arrange("list");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("没有正在运行的后台任务");
    }

    [Fact]
    public async Task List_WithExtraArg_RejectsWithoutListing() {
        var (cmd, context, _) = Arrange("list extra");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知参数: extra");
        output.Should().NotContain("没有正在运行的后台任务");
    }

    [Fact]
    public async Task Create_InvalidPriority_RejectsWithoutCallingService() {
        var (cmd, context, taskService) = Arrange("create 体验测试 --priority bogus");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("无效优先级: bogus");
        output.Should().Contain("critical", "候选值必须含实际支持的 critical");
        taskService.Verify(s => s.CreateTaskAsync(
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<DateTime?>(),
            It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<CancellationToken>()), Times.Never,
            "非法优先级不能创建任务");
    }

    [Fact]
    public async Task Create_MissingOptionValue_RejectsInsteadOfFoldingIntoTitle() {
        var (cmd, context, taskService) = Arrange("create 缺值测试 --priority");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("选项 --priority 缺少取值");
        output.Should().NotContain("创建任务成功");
        taskService.Verify(s => s.CreateTaskAsync(
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<DateTime?>(),
            It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Create_UnknownOption_RejectsInsteadOfFoldingIntoTitle() {
        var (cmd, context, taskService) = Arrange("create 测试任务 --bogus x");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知选项: --bogus");
        taskService.Verify(s => s.CreateTaskAsync(
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<DateTime?>(),
            It.IsAny<string>(), It.IsAny<List<string>?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Create_WithAssignee_EchoesOwnerAndCanonicalPriority() {
        var (cmd, context, taskService) = Arrange("create 正常任务 --priority HIGH --assignee 小王");
        taskService.Setup(s => s.CreateTaskAsync(
                "正常任务", null, "小王", null, TodoPriorityEnumConstants.High, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<TaskItem?>.Ok(new TaskItem {
                Id = "task-1",
                Title = "正常任务",
                Assignee = "小王",
                Priority = TodoPriority.High,
            }));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("创建任务成功");
        output.Should().Contain("负责人: 小王", "成功回执要能让用户确认负责人已记下");
        output.Should().Contain("优先级: high", "大小写归一后再展示");
    }

    [Fact]
    public async Task Create_QuotedMultiWordTitle_StripsOuterQuotes() {
        var (cmd, context, taskService) = Arrange("create \"带 空格 标题\"");
        taskService.Setup(s => s.CreateTaskAsync(
                "带 空格 标题", null, null, null, TodoPriorityEnumConstants.Medium, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<TaskItem?>.Ok(new TaskItem { Id = "task-1", Title = "带 空格 标题" }));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        taskService.Verify(s => s.CreateTaskAsync(
            "带 空格 标题", null, null, null, TodoPriorityEnumConstants.Medium, null, It.IsAny<CancellationToken>()), Times.Once);
        output.Should().Contain("标题: 带 空格 标题");
    }

    [Fact]
    public async Task Update_QuotedMultiWordTitle_ConsumesAllWordsAndStripsQuotes() {
        UpdateTaskRequest? captured = null;
        var (cmd, context, taskService) = Arrange("update task-1 --title \"新的 标题\" --status in_progress");
        taskService.Setup(s => s.UpdateTaskAsync(It.IsAny<UpdateTaskRequest>(), It.IsAny<CancellationToken>()))
            .Callback<UpdateTaskRequest, CancellationToken>((request, _) => captured = request)
            .ReturnsAsync(OperationResult<TaskItem?>.Ok(new TaskItem { Id = "task-1", Title = "新的 标题" }));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        captured.Should().NotBeNull();
        captured!.Title.Should().Be("新的 标题", "带引号多词标题应整段保留且不含外层引号");
        captured.Status.Should().Be(TodoStatusEnumConstants.InProgress);
        output.Should().Contain("标题: 新的 标题");
    }

    [Fact]
    public async Task Update_InvalidStatus_RejectsWithoutCallingService() {
        var (cmd, context, taskService) = Arrange("update task-1 --status bogus");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("无效状态: bogus");
        output.Should().Contain("in_progress", "候选状态必须完整列出");
        taskService.Verify(s => s.UpdateTaskAsync(It.IsAny<UpdateTaskRequest>(), It.IsAny<CancellationToken>()), Times.Never,
            "非法状态不能写入任务");
    }

    [Fact]
    public async Task Update_MissingOptionValue_RejectsInsteadOfReportingSuccess() {
        var (cmd, context, taskService) = Arrange("update task-1 --priority");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("选项 --priority 缺少取值");
        output.Should().NotContain("更新任务 task-1 成功");
        taskService.Verify(s => s.UpdateTaskAsync(It.IsAny<UpdateTaskRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Update_UnknownOption_RejectsInsteadOfReportingSuccess() {
        var (cmd, context, taskService) = Arrange("update task-1 --bogus x");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("未知参数: --bogus");
        taskService.Verify(s => s.UpdateTaskAsync(It.IsAny<UpdateTaskRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Kill_WithExtraArgs_RejectsBeforeStoppingAnything() {
        var (cmd, context, taskService) = Arrange("kill task-1 extra");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("多余参数: extra");
        output.Should().Contain("用法: /tasks kill <id>");
        taskService.Verify(s => s.StopTaskAsync(It.IsAny<TaskId>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Todo_WithExtraArgs_RejectsWithUsage() {
        var (cmd, context, _) = Arrange("todo extra");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("多余参数: extra");
        output.Should().Contain("用法: /tasks todo");
    }

    [Fact]
    public async Task Detail_ShowsCanonicalLowercasePriority() {
        var (cmd, context, taskService) = Arrange("detail task-1");
        taskService.Setup(s => s.GetTaskAsync(TaskId.From("task-1"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TaskItem {
                Id = "task-1",
                Title = "详情任务",
                Status = TodoStatusEnumConstants.Pending,
                Priority = TodoPriority.Critical,
            });

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("优先级: critical", "详情与 create/update 同一口径用小写枚举值");
        output.Should().NotContain("优先级: Critical");
    }

    [Fact]
    public async Task Update_MultipleFields_EchoesActualChanges() {
        var (cmd, context, taskService) = Arrange("update task-1 --title 新标题 --status in_progress --priority critical");
        taskService.Setup(s => s.UpdateTaskAsync(It.IsAny<UpdateTaskRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationResult<TaskItem?>.Ok(new TaskItem { Id = "task-1", Title = "新标题" }));

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("更新任务 task-1 成功");
        output.Should().Contain("标题: 新标题");
        output.Should().Contain("状态: in_progress");
        output.Should().Contain("优先级: critical");
    }
    private static (TasksCommand Command, ChatCommandContext Context, Mock<IGoalRegistry> GoalRegistry, Mock<ICronTaskStore> CronStore) ArrangeOverview(string arguments) {
        var goalRegistry = new Mock<IGoalRegistry>();
        goalRegistry.Setup(g => g.ListActiveGoalsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<GoalState> {
                new() { GoalId = GoalId.From("goal-1"), Objective = "跑通全量测试", Status = GoalStatus.Pursuing },
            });
        var cronStore = new Mock<ICronTaskStore>();
        cronStore.Setup(c => c.GetAllTasksAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CronTask> {
                new() { Id = "cron-1", CronExpression = "0 9 * * *", Prompt = "每日巡检", CreatedAt = 0 },
            });
        var transcript = new Mock<ITranscriptService>();
        transcript.Setup(t => t.ListTranscriptsAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TranscriptSummary> {
                new() { SessionId = SessionId.From("test-session-fork-0001"), MessageCount = 3 },
                new() { SessionId = SessionId.From("other-session"), MessageCount = 9 },
            });
        var sp = new ServiceCollection();
        sp.AddSingleton(transcript.Object);
        var services = new CommandServices {
            ChatService = Mock.Of<IChatService>(),
            CodeService = Mock.Of<ICodeService>(),
            PlanService = Mock.Of<IPlanService>(),
            FileSystem = TestFileSystem.Current,
            ServiceProvider = sp.BuildServiceProvider(),
            GoalRegistry = goalRegistry.Object,
            CronTaskStore = cronStore.Object,
        };
        var context = CommandTestHarness.CreateContext(services, arguments: arguments);
        return (new TasksCommand(), context, goalRegistry, cronStore);
    }

    [Fact]
    public async Task List_OverviewFlagDefaultOff_ShowsNoOverviewRows() {
        var (cmd, context, _, _) = ArrangeOverview("list");

        var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

        output.Should().Contain("没有正在运行的后台任务");
        output.Should().NotContain("[Goal]");
        output.Should().NotContain("[Cron]");
        output.Should().NotContain("[Fork]");
    }

    [Fact]
    public async Task List_OverviewOn_ListsGoalCronForkRows() {
        var (cmd, context, _, _) = ArrangeOverview("list");
        var prevUnified = Environment.GetEnvironmentVariable("JCC_TASKS_OVERVIEW_UNIFIED");
        var prevGoal = Environment.GetEnvironmentVariable("JCC_TASKS_OVERVIEW_GOAL");
        var prevCron = Environment.GetEnvironmentVariable("JCC_TASKS_OVERVIEW_CRON");
        var prevFork = Environment.GetEnvironmentVariable("JCC_TASKS_OVERVIEW_FORK");
        try {
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_UNIFIED", "1");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("[Goal] goal-1 — 跑通全量测试");
            output.Should().Contain("[Cron] cron-1 — 0 9 * * * → 每日巡检");
            output.Should().Contain("[Fork] test-session-fork-0001 — 3 条消息");
            output.Should().NotContain("other-session", "只列当前会话的 fork 分支");
        } finally {
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_UNIFIED", prevUnified);
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_GOAL", prevGoal);
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_CRON", prevCron);
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_FORK", prevFork);
        }
    }

    [Fact]
    public async Task List_OverviewSubSwitchOff_HidesThatCategory() {
        var (cmd, context, _, _) = ArrangeOverview("list");
        var prevUnified = Environment.GetEnvironmentVariable("JCC_TASKS_OVERVIEW_UNIFIED");
        var prevGoal = Environment.GetEnvironmentVariable("JCC_TASKS_OVERVIEW_GOAL");
        try {
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_UNIFIED", "1");
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_GOAL", "0");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().NotContain("[Goal]");
            output.Should().Contain("[Cron]");
        } finally {
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_UNIFIED", prevUnified);
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_GOAL", prevGoal);
        }
    }

    [Fact]
    public async Task Kill_GoalId_PausesGoal() {
        var (cmd, context, goalRegistry, _) = ArrangeOverview("kill goal-1");
        var engine = new Mock<IGoalEngine>();
        engine.SetupGet(e => e.CurrentState).Returns(new GoalState {
            GoalId = GoalId.From("goal-1"), Objective = "跑通全量测试", Status = GoalStatus.Pursuing,
        });
        goalRegistry.Setup(g => g.GetEngine(GoalId.From("goal-1"))).Returns(engine.Object);
        var prevUnified = Environment.GetEnvironmentVariable("JCC_TASKS_OVERVIEW_UNIFIED");
        try {
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_UNIFIED", "1");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("已暂停目标: goal-1");
            engine.Verify(e => e.PauseAsync(It.IsAny<CancellationToken>()), Times.Once);
        } finally {
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_UNIFIED", prevUnified);
        }
    }

    [Fact]
    public async Task Kill_CronId_RemovesScheduledTask() {
        var (cmd, context, _, cronStore) = ArrangeOverview("kill cron-1");
        cronStore.Setup(c => c.RemoveTasksAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var prevUnified = Environment.GetEnvironmentVariable("JCC_TASKS_OVERVIEW_UNIFIED");
        try {
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_UNIFIED", "1");

            var (_, output) = await CommandTestHarness.CaptureOutputAsync(() => cmd.ExecuteAsync(context));

            output.Should().Contain("已删除定时任务: cron-1");
            cronStore.Verify(c => c.RemoveTasksAsync(
                It.Is<IEnumerable<string>>(ids => ids.Contains("cron-1")), It.IsAny<CancellationToken>()), Times.Once);
        } finally {
            Environment.SetEnvironmentVariable("JCC_TASKS_OVERVIEW_UNIFIED", prevUnified);
        }
    }
}
