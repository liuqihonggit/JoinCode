namespace JoinCode.ChatCommands;

/// <summary>
/// /tasks 命令 — 列出和管理后台任务，支持 kill/detail/create/update/complete/todo 等操作。
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Tasks, Description = "列出和管理后台任务", Usage = "/tasks [list|kill|detail|create|update|complete|todo]", Category = ChatCommandCategory.Task, Aliases = ["task", "bashes"], ExposeToMcp = true, IsAvailableWithoutLogin = true)]
[ChatCommandArg("action", Type = "string", Description = "操作: list=列出后台任务, detail <id>=查看详情, create=创建任务, update <id>=更新, complete <id>=完成, kill <id>=中止, todo=待办管理", Enum = new[] { "list", "kill", "detail", "create", "update", "complete", "todo" })]
public sealed class TasksCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /tasks 命令，根据子操作分发到对应的后台任务管理逻辑。
    /// </summary>
    /// <param name="context">命令执行上下文。</param>
    /// <returns>命令执行结果。</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 0 && ChatCommandBase.IsHelpFlag(args[0])) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("可用操作: list, kill <id>, detail <id>, create, update <id>, complete <id>, todo");
            return ChatCommandResult.Continue();
        }
        var action = args.Length > 0 ? args[0].ToLowerInvariant() : null;
        if (action is not null && args.Length > 1 && ChatCommandBase.IsHelpFlag(args[1])) {
            WriteSubCommandHelp(action);
            return ChatCommandResult.Continue();
        }

        if (action is null || action == "list") {
            if (args.Length > 1) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {args[1]}。用法: /tasks list{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }
            await ListBackgroundTasksAsync(context).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }

        switch (action) {
            case TasksActionEnumConstants.Kill:
            await KillTaskAsync(context, args).ConfigureAwait(false);
            break;
            case TasksActionEnumConstants.Detail:
            await ShowTaskDetailAsync(context, args).ConfigureAwait(false);
            break;
            case CrudActionEnumConstants.Create:
            case CrudActionEnumConstants.New:
            await CreateTaskAsync(context, args).ConfigureAwait(false);
            break;
            case CrudActionEnumConstants.Update:
            await UpdateTaskAsync(context, args).ConfigureAwait(false);
            break;
            case TasksActionEnumConstants.Complete:
            await CompleteTaskAsync(context, args).ConfigureAwait(false);
            break;
            case TasksActionEnumConstants.Todo:
            await ListTodosAsync(context, args).ConfigureAwait(false);
            break;
            default:
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知操作: {action}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("可用操作: list, kill, detail, create, update, complete, todo");
            break;
        }

        return ChatCommandResult.Continue();
    }

    private void WriteSubCommandHelp(string action) {
        var usage = action switch {
            "list" or "ls" => "用法: /tasks list",
            TasksActionEnumConstants.Kill => "用法: /tasks kill <id>",
            TasksActionEnumConstants.Detail => "用法: /tasks detail <id>",
            CrudActionEnumConstants.Create or CrudActionEnumConstants.New => "用法: /tasks create <标题> [--priority <low|medium|high|critical>] [--assignee <负责人>]",
            CrudActionEnumConstants.Update => "用法: /tasks update <id> [--title <新标题>] [--status <pending|in_progress|completed|cancelled>] [--priority <low|medium|high|critical>]",
            TasksActionEnumConstants.Complete => "用法: /tasks complete <id>",
            TasksActionEnumConstants.Todo => "用法: /tasks todo",
            _ => $"用法: {Usage}"
        };
        TerminalHelper.WriteLine(usage);
    }

    private static async Task ListBackgroundTasksAsync(ChatCommandContext context) {
        var allTasks = new List<(string Id, string Type, string Description, string Status)>();

        var shellService = ChatCommandBase.GetService<ISystemActuatorRegistry>(context, typeof(ISystemActuatorRegistry));
        if (shellService is not null) {
            var tasks = await shellService.ListTasksAsync(context.CancellationToken).ConfigureAwait(false);
            var running = tasks.Where(t => t.Status == TaskExecutionStatus.Running || t.Status == TaskExecutionStatus.Pending).ToList();
            foreach (var t in running) {
                var status = t.Status == TaskExecutionStatus.Running ? "运行中" : "等待中";
                allTasks.Add((t.TaskId.Value, "Shell", t.Command, status));
            }
        }

        var agentCoordinator = ChatCommandBase.GetService<IAgentService>(context, typeof(IAgentService));
        if (agentCoordinator is not null) {
            var agents = await agentCoordinator.GetRunningAgentsAsync(context.CancellationToken).ConfigureAwait(false);
            foreach (var a in agents) {
                allTasks.Add((a.Id, "Agent", a.DisplayName ?? a.Variant?.ToValue() ?? a.Role.ToValue() ?? "Unknown", "运行中"));
            }
        }

        if (JccFeatureFlags.TasksOverviewUnifiedEnabled) {
            if (JccFeatureFlags.TasksOverviewGoalEnabled)
                allTasks.AddRange(await CollectGoalRowsAsync(context).ConfigureAwait(false));
            if (JccFeatureFlags.TasksOverviewCronEnabled)
                allTasks.AddRange(await CollectCronRowsAsync(context).ConfigureAwait(false));
            if (JccFeatureFlags.TasksOverviewForkEnabled)
                allTasks.AddRange(await CollectForkRowsAsync(context).ConfigureAwait(false));
        }

        if (allTasks.Count == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}没有正在运行的后台任务{AnsiStyleEnumConstants.Reset}");
        } else if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            // 交互模式：PaginatedList
            var list = new PaginatedList<(string Id, string Type, string Description, string Status)>(
                "后台任务",
                allTasks.ToArray(),
                t => $"  [{t.Type}] {t.Id} — {t.Description} ({t.Status})",
                pageSize: 10);

            await list.ShowAsync(context.CancellationToken).ConfigureAwait(false);
        } else {
            // 非交互模式：纯文本
            foreach (var t in allTasks) {
                var statusColor = t.Status == "运行中" ? TerminalColors.Warning : TerminalColors.Muted;
                TerminalHelper.WriteLine($"{statusColor}● [{t.Type}] {t.Id} — {t.Description}{AnsiStyleEnumConstants.Reset}");
            }
        }

        TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /tasks kill <id> 停止任务, /tasks detail <id> 查看详情{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"{TerminalColors.Muted}任务管理: /tasks create|update|complete|todo{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>收集活跃目标（/goal）行 — 对齐 Claude Code 2.1.329 的 /tasks 会话目标行。</summary>
    private static async Task<List<(string, string, string, string)>> CollectGoalRowsAsync(ChatCommandContext context) {
        var rows = new List<(string, string, string, string)>();
        try {
            var goalRegistry = context.TryGetCommandServices()?.GoalRegistry;
            if (goalRegistry is null)
                return rows;
            var goals = await goalRegistry.ListActiveGoalsAsync(context.CancellationToken).ConfigureAwait(false);
            foreach (var goal in goals)
                rows.Add((goal.GoalId.ToString(), "Goal", goal.Objective, GoalStatusText(goal.Status)));
        } catch (Exception ex) {
            Diag.WriteLifecycle($"[TASKS] goal overview failed: {ex.GetType().Name}: {ex.Message}");
        }
        return rows;
    }

    /// <summary>收集定时任务（Cron）行 — 对齐 Claude Code 2.1.329 的 /tasks 已调度任务行。</summary>
    private static async Task<List<(string, string, string, string)>> CollectCronRowsAsync(ChatCommandContext context) {
        var rows = new List<(string, string, string, string)>();
        try {
            var cronStore = context.TryGetCommandServices()?.CronTaskStore;
            if (cronStore is null)
                return rows;
            var tasks = await cronStore.GetAllTasksAsync(context.CancellationToken).ConfigureAwait(false);
            foreach (var task in tasks) {
                var prompt = task.Prompt.Length <= 60 ? task.Prompt : string.Concat(task.Prompt.AsSpan(0, 60), "…");
                rows.Add((task.Id, "Cron", $"{task.CronExpression} → {prompt}", "已调度"));
            }
        } catch (Exception ex) {
            Diag.WriteLifecycle($"[TASKS] cron overview failed: {ex.GetType().Name}: {ex.Message}");
        }
        return rows;
    }

    /// <summary>收集当前会话的 /fork 分支行 — 对齐 Claude Code 2.1.329 的「this conversation's forks」。</summary>
    private static async Task<List<(string, string, string, string)>> CollectForkRowsAsync(ChatCommandContext context) {
        var rows = new List<(string, string, string, string)>();
        try {
            if (context.SessionId.IsEmpty)
                return rows;
            var transcript = ChatCommandBase.GetOptionalService<ITranscriptService>(context, typeof(ITranscriptService));
            if (transcript is null)
                return rows;
            var summaries = await transcript.ListTranscriptsAsync(200, context.CancellationToken).ConfigureAwait(false);
            var prefix = context.SessionId.Value + "-fork-";
            foreach (var summary in summaries.Where(s => s.SessionId.Value.StartsWith(prefix, StringComparison.Ordinal)))
                rows.Add((summary.SessionId.Value, "Fork", $"{summary.MessageCount} 条消息", "分支"));
        } catch (Exception ex) {
            Diag.WriteLifecycle($"[TASKS] fork overview failed: {ex.GetType().Name}: {ex.Message}");
        }
        return rows;
    }

    private static string GoalStatusText(GoalStatus status) => status switch {
        GoalStatus.Pursuing => "运行中",
        GoalStatus.Paused => "已暂停",
        GoalStatus.Achieved => "已完成",
        GoalStatus.Unmet => "未完成",
        GoalStatus.BudgetLimited => "预算耗尽",
        _ => status.ToString()
    };

    /// <summary>停止会话总览项 — 目标暂停 / 定时任务删除；命中返回 true。</summary>
    private static async Task<bool> TryKillOverviewTaskAsync(ChatCommandContext context, string taskId) {
        if (!JccFeatureFlags.TasksOverviewUnifiedEnabled)
            return false;

        if (JccFeatureFlags.TasksOverviewGoalEnabled) {
            var goalRegistry = context.TryGetCommandServices()?.GoalRegistry;
            var goalEngine = goalRegistry?.GetEngine(GoalId.From(taskId));
            if (goalEngine?.CurrentState is not null) {
                await goalEngine.PauseAsync(context.CancellationToken).ConfigureAwait(false);
                TerminalHelper.WriteLine($"{TerminalColors.Success}已暂停目标: {taskId}{AnsiStyleEnumConstants.Reset}");
                return true;
            }
        }

        if (!JccFeatureFlags.TasksOverviewCronEnabled)
            return false;

        var cronStore = context.TryGetCommandServices()?.CronTaskStore;
        if (cronStore is null)
            return false;

        var cronTasks = await cronStore.GetAllTasksAsync(context.CancellationToken).ConfigureAwait(false);
        if (!cronTasks.Any(t => string.Equals(t.Id, taskId, StringComparison.Ordinal)))
            return false;

        await cronStore.RemoveTasksAsync([taskId], context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.WriteLine($"{TerminalColors.Success}已删除定时任务: {taskId}{AnsiStyleEnumConstants.Reset}");
        return true;
    }

    private static async Task KillTaskAsync(ChatCommandContext context, string[] args) {
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /tasks kill <id>{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (RejectExtraArgs(args, 2, "/tasks kill <id>")) return;

        var taskId = args[1];

        var shellService = ChatCommandBase.GetService<ISystemActuatorRegistry>(context, typeof(ISystemActuatorRegistry));
        if (shellService is not null) {
            var cancelled = await shellService.CancelTaskAsync(TaskId.From(taskId), context.CancellationToken).ConfigureAwait(false);
            if (cancelled) {
                TerminalHelper.WriteLine($"{TerminalColors.Success}已停止 Shell 任务: {taskId}{AnsiStyleEnumConstants.Reset}");
                await NotifyUserCancelledAsync(context, "shell", TaskId.From(taskId)).ConfigureAwait(false);
                return;
            }
        }

        var agentCoordinator = ChatCommandBase.GetService<IAgentService>(context, typeof(IAgentService));
        if (agentCoordinator is not null) {
            var stopped = await agentCoordinator.StopAgentAsync(AgentId.From(taskId), context.CancellationToken).ConfigureAwait(false);
            if (stopped) {
                TerminalHelper.WriteLine($"{TerminalColors.Success}已停止 Agent: {taskId}{AnsiStyleEnumConstants.Reset}");
                return;
            }
        }

        var taskService = context.GetCommandServices().TaskService;
        if (taskService is not null) {
            var result = await taskService.StopTaskAsync(TaskId.From(taskId), reason: "Killed by /tasks kill", cancellationToken: context.CancellationToken).ConfigureAwait(false);
            if (result.Success) {
                TerminalHelper.WriteLine($"{TerminalColors.Success}已停止任务: {taskId}{AnsiStyleEnumConstants.Reset}");
                return;
            }
        }

        if (await TryKillOverviewTaskAsync(context, taskId).ConfigureAwait(false))
            return;

        TerminalHelper.WriteLine($"{TerminalColors.Error}未找到任务: {taskId}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /tasks list 查看任务列表{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 回灌"用户在前台取消了后台任务"给主代理（ADR 0172 / ADR 0177）
    /// <para>停止成功只说明进程被杀掉；主代理若不知道，仍会继续等一个不会出结果的任务。
    /// 空闲时唤醒开轮，运行中进注入邮箱；没有唤醒目标时用邮箱保底。</para>
    /// </summary>
    /// <param name="context">命令上下文（提供会话 ID 与服务容器）。</param>
    /// <param name="kind">任务类别（shell / fork / teammate）。</param>
    /// <param name="taskId">任务标识。</param>
    private static async Task NotifyUserCancelledAsync(ChatCommandContext context, string kind, TaskId taskId) {
        if (context.SessionId.IsEmpty)
            return;
            var sessionId = context.SessionId;

        var text = BackgroundEventTexts.UserCancelled(kind, taskId);
        var waker = ChatCommandBase.GetService<IAgentWaker>(context, typeof(IAgentWaker));
        var mailbox = ChatCommandBase.GetService<ISteerInputMailbox>(context, typeof(ISteerInputMailbox));

        if (waker is null) {
            mailbox?.Enqueue(sessionId, text);
            return;
        }

        try {
            var outcome = await waker.WakeAsync(sessionId, WakeReason.BackgroundTaskCancelled, text).ConfigureAwait(false);
            if (outcome is WakeOutcome.StartedTurn or WakeOutcome.Throttled)
                return;
            mailbox?.Enqueue(sessionId, text);
        } catch {
            // 唤醒失败不能吞掉取消事实 — 邮箱是最后保底
            mailbox?.Enqueue(sessionId, text);
        }
    }

    private static async Task ShowTaskDetailAsync(ChatCommandContext context, string[] args) {
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /tasks detail <id>{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (RejectExtraArgs(args, 2, "/tasks detail <id>")) return;

        var taskId = args[1];

        var shellService = ChatCommandBase.GetService<ISystemActuatorRegistry>(context, typeof(ISystemActuatorRegistry));
        if (shellService is not null) {
            var task = await shellService.GetTaskAsync(TaskId.From(taskId), context.CancellationToken).ConfigureAwait(false);
            if (task is not null) {
                await RenderShellTaskDetailAsync(shellService, task, TaskId.From(taskId), context.CancellationToken).ConfigureAwait(false);
                return;
            }
        }

        var taskService = context.GetCommandServices().TaskService;
        if (taskService is not null) {
            var task = await taskService.GetTaskAsync(TaskId.From(taskId), context.CancellationToken).ConfigureAwait(false);
            if (task is not null) {
                RenderTaskServiceDetail(task);
                return;
            }
        }

        TerminalHelper.WriteLine($"{TerminalColors.Error}未找到任务: {taskId}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /tasks list 查看任务列表{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 渲染 Shell 任务详情 — 对齐 TS bashes.tsx 中的任务详情展示
    /// </summary>
    private static async Task RenderShellTaskDetailAsync(ISystemActuatorRegistry shellService, SystemActuatorBackgroundTaskInfo task, TaskId taskId, CancellationToken ct) {
        TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Bold}── Shell 任务详情 ──{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"  ID: {task.TaskId}");
        TerminalHelper.WriteLine($"  命令: {task.Command}");
        TerminalHelper.WriteLine($"  状态: {task.Status}");
        if (task.ExitCode.HasValue)
            TerminalHelper.WriteLine($"  退出码: {task.ExitCode}");
        if (task.AgentId is not null)
            TerminalHelper.WriteLine($"  Agent: {task.AgentId}");

        var output = await shellService.GetTaskOutputAsync(taskId, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(output))
            return;

        TerminalHelper.WriteLine($"{TerminalColors.Muted}── 输出 ──{AnsiStyleEnumConstants.Reset}");
        var lines = output.Split('\n');
        var displayLines = lines.Length > 30 ? lines[^30..] : lines;
        foreach (var line in displayLines)
            TerminalHelper.WriteLine($"  {line}");
        if (lines.Length > 30)
            TerminalHelper.WriteLine($"  {TerminalColors.Muted}... (显示最后 30 行){AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 渲染 Task Service 任务详情
    /// </summary>
    private static void RenderTaskServiceDetail(TaskItem task) {
        TerminalHelper.WriteLine($"{AnsiStyleEnumConstants.Bold}── 任务详情 ──{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"  ID: {task.Id}");
        TerminalHelper.WriteLine($"  标题: {task.Title}");
        TerminalHelper.WriteLine($"  状态: {task.Status}");
        TerminalHelper.WriteLine($"  优先级: {task.Priority.ToValue()}");
        if (task.Assignee is not null)
            TerminalHelper.WriteLine($"  负责人: {task.Assignee}");
    }

    private static readonly string[] PriorityValues = [
        TodoPriorityEnumConstants.Low,
        TodoPriorityEnumConstants.Medium,
        TodoPriorityEnumConstants.High,
        TodoPriorityEnumConstants.Critical,
    ];

    private static readonly string[] StatusValues = [
        TodoStatusEnumConstants.Pending,
        TodoStatusEnumConstants.InProgress,
        TodoStatusEnumConstants.Completed,
        TodoStatusEnumConstants.Cancelled,
    ];

    private static async Task CreateTaskAsync(ChatCommandContext context, string[] args) {
        if (args.Length == 2 && ChatCommandBase.IsHelpFlag(args[1])) {
            TerminalHelper.WriteLine($"用法: /tasks create <标题> [--priority <{string.Join("|", PriorityValues)}>] [--assignee <负责人>]");
            TerminalHelper.WriteLine("示例: /tasks create 修复登录问题 --priority high --assignee 小王");
            return;
        }
        var taskService = context.GetCommandServices().TaskService;
        if (taskService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}任务服务不可用{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (args.Length < 2) {
            PrintCreateUsage();
            return;
        }

        if (!TryParseCreateArgs(args, out var title, out var priority, out var assignee)) {
            return;
        }

        var result = await taskService.CreateTaskAsync(
            title: title,
            description: null,
            assignee: assignee,
            dueDate: null,
            priority: priority,
            tags: null,
            cancellationToken: context.CancellationToken).ConfigureAwait(false);

        PrintCreateTaskResult(result, priority, assignee);
    }

    private static bool TryParseCreateArgs(string[] args, out string title, out string priority, out string? assignee) {
        var titleParts = new List<string>();
        priority = TodoPriorityEnumConstants.Medium;
        assignee = null;

        // 选项只认 --priority/--assignee；缺值和未知选项必须立即失败，
        // 不能像旧实现那样把 "--priority" 原样拼进标题、再回执一条假成功。
        for (var i = 1; i < args.Length; i++) {
            var token = args[i];
            if (token is "--priority") {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}选项 --priority 缺少取值（可选: {string.Join(", ", PriorityValues)}）{AnsiStyleEnumConstants.Reset}");
                    title = string.Empty;
                    return false;
                }
                if (!TryNormalizePriority(ChatCommandBase.Unquote(args[++i]), out priority)) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}无效优先级: {ChatCommandBase.Unquote(args[i])}（可选: {string.Join(", ", PriorityValues)}）{AnsiStyleEnumConstants.Reset}");
                    title = string.Empty;
                    return false;
                }
            } else if (token is "--assignee") {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)) {
                    TerminalHelper.WriteLine($"{TerminalColors.Error}选项 --assignee 缺少取值{AnsiStyleEnumConstants.Reset}");
                    title = string.Empty;
                    return false;
                }
                assignee = ChatCommandBase.Unquote(args[++i]);
            } else if (token.StartsWith("--", StringComparison.Ordinal)) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {token}{AnsiStyleEnumConstants.Reset}");
                title = string.Empty;
                return false;
            } else {
                titleParts.Add(token);
            }
        }

        title = ChatCommandBase.Unquote(string.Join(" ", titleParts).Trim());
        if (string.IsNullOrWhiteSpace(title)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}标题不能为空{AnsiStyleEnumConstants.Reset}");
            return false;
        }
        if (assignee is not null && string.IsNullOrWhiteSpace(assignee)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}选项 --assignee 缺少取值{AnsiStyleEnumConstants.Reset}");
            return false;
        }
        return true;
    }

    private static void PrintCreateTaskResult(OperationResult<TaskItem?> result, string priority, string? assignee) {
        if (result.Success) {
            TerminalHelper.WriteLine($"{TerminalColors.Success}创建任务成功{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"  ID: {result.Data?.Id}");
            TerminalHelper.WriteLine($"  标题: {result.Data?.Title}");
            TerminalHelper.WriteLine($"  优先级: {priority}");
            if (assignee is not null) {
                TerminalHelper.WriteLine($"  负责人: {assignee}");
            }
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}创建任务失败: {result.ErrorMessage}{AnsiStyleEnumConstants.Reset}");
        }
    }

    /// <summary>多余位置参数统一拒绝 — 静默忽略会让用户以为额外参数生效了。</summary>
    private static bool RejectExtraArgs(string[] args, int allowed, string usage) {
        if (args.Length <= allowed) return false;

        TerminalHelper.WriteLine($"{TerminalColors.Error}多余参数: {string.Join(" ", args[allowed..])}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine($"用法: {usage}");
        return true;
    }

    private static void PrintCreateUsage() {
        TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /tasks create <标题> [--priority <{string.Join("|", PriorityValues)}>] [--assignee <负责人>]{AnsiStyleEnumConstants.Reset}");
    }

    private static bool TryNormalizePriority(string? raw, out string normalized) {
        foreach (var value in PriorityValues) {
            if (string.Equals(value, raw?.Trim(), StringComparison.OrdinalIgnoreCase)) {
                normalized = value;
                return true;
            }
        }

        normalized = string.Empty;
        return false;
    }

    private static bool TryNormalizeStatus(string? raw, out string normalized) {
        foreach (var value in StatusValues) {
            if (string.Equals(value, raw?.Trim(), StringComparison.OrdinalIgnoreCase)) {
                normalized = value;
                return true;
            }
        }

        normalized = string.Empty;
        return false;
    }

    private static async Task UpdateTaskAsync(ChatCommandContext context, string[] args) {
        if (args.Length == 2 && ChatCommandBase.IsHelpFlag(args[1])) {
            TerminalHelper.WriteLine("用法: /tasks update <id> [--title <标题>] [--status <状态>] [--priority <优先级>]");
            TerminalHelper.WriteLine("示例: /tasks update task-1 --status in_progress");
            return;
        }
        var taskService = context.GetCommandServices().TaskService;
        if (taskService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}任务服务不可用{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (args.Length < 3) {
            PrintUpdateUsage();
            return;
        }

        var taskId = args[1];
        if (!TryParseUpdateOptions(args, out var newTitle, out var newStatus, out var newPriority, out var hasChange)) return;

        // 全部字段为空时服务端仍返回成功，用户会以为改过；没有有效变更就不发请求。
        if (!hasChange) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}没有要更新的字段{AnsiStyleEnumConstants.Reset}");
            PrintUpdateUsage();
            return;
        }

        var result = await taskService.UpdateTaskAsync(
            new UpdateTaskRequest {
                TaskId = TaskId.From(taskId),
                Title = newTitle,
                Status = newStatus,
                Priority = newPriority,
            },
            cancellationToken: context.CancellationToken).ConfigureAwait(false);

        if (result.Success) {
            TerminalHelper.WriteLine($"{TerminalColors.Success}更新任务 {taskId} 成功{AnsiStyleEnumConstants.Reset}");
            if (newTitle is not null) TerminalHelper.WriteLine($"  标题: {newTitle}");
            if (newStatus is not null) TerminalHelper.WriteLine($"  状态: {newStatus}");
            if (newPriority is not null) TerminalHelper.WriteLine($"  优先级: {newPriority}");
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}更新任务失败: {result.ErrorMessage}{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static bool TryParseUpdateOptions(
        string[] args, out string? newTitle, out string? newStatus, out string? newPriority, out bool hasChange) {
        newTitle = null;
        newStatus = null;
        newPriority = null;
        hasChange = false;

        for (var i = 2; i < args.Length; i++) {
            var token = args[i];
            switch (token) {
                case "--title":
                    if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)) {
                        TerminalHelper.WriteLine($"{TerminalColors.Error}选项 --title 缺少取值{AnsiStyleEnumConstants.Reset}");
                        return false;
                    }
                    var titleParts = new List<string>();
                    while (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) {
                        titleParts.Add(args[++i]);
                    }
                    newTitle = ChatCommandBase.Unquote(string.Join(" ", titleParts).Trim());
                    if (newTitle.Length == 0) {
                        TerminalHelper.WriteLine($"{TerminalColors.Error}选项 --title 缺少取值{AnsiStyleEnumConstants.Reset}");
                        return false;
                    }
                    hasChange = true;
                    break;
                case "--status":
                    if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)) {
                        TerminalHelper.WriteLine($"{TerminalColors.Error}选项 --status 缺少取值（可选: {string.Join(", ", StatusValues)}）{AnsiStyleEnumConstants.Reset}");
                        return false;
                    }
                    if (!TryNormalizeStatus(ChatCommandBase.Unquote(args[++i]), out newStatus)) {
                        TerminalHelper.WriteLine($"{TerminalColors.Error}无效状态: {ChatCommandBase.Unquote(args[i])}（可选: {string.Join(", ", StatusValues)}）{AnsiStyleEnumConstants.Reset}");
                        return false;
                    }
                    hasChange = true;
                    break;
                case "--priority":
                    if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)) {
                        TerminalHelper.WriteLine($"{TerminalColors.Error}选项 --priority 缺少取值（可选: {string.Join(", ", PriorityValues)}）{AnsiStyleEnumConstants.Reset}");
                        return false;
                    }
                    if (!TryNormalizePriority(ChatCommandBase.Unquote(args[++i]), out newPriority)) {
                        TerminalHelper.WriteLine($"{TerminalColors.Error}无效优先级: {ChatCommandBase.Unquote(args[i])}（可选: {string.Join(", ", PriorityValues)}）{AnsiStyleEnumConstants.Reset}");
                        return false;
                    }
                    hasChange = true;
                    break;
                default:
                    TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {token}{AnsiStyleEnumConstants.Reset}");
                    PrintUpdateUsage();
                    return false;
            }
        }
        return true;
    }

    private static void PrintUpdateUsage() {
        TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /tasks update <id> [--title <新标题>] [--status <{string.Join("|", StatusValues)}>] [--priority <{string.Join("|", PriorityValues)}>]{AnsiStyleEnumConstants.Reset}");
    }

    private static async Task CompleteTaskAsync(ChatCommandContext context, string[] args) {
        var taskService = context.GetCommandServices().TaskService;
        if (taskService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}任务服务不可用{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /tasks complete <id>{AnsiStyleEnumConstants.Reset}");
            return;
        }
        if (RejectExtraArgs(args, 2, "/tasks complete <id>")) return;

        var taskId = args[1];

        var result = await taskService.UpdateTaskAsync(
            new UpdateTaskRequest {
                TaskId = TaskId.From(taskId),
                Status = TodoStatus.Completed.ToValue(),
            },
            cancellationToken: context.CancellationToken).ConfigureAwait(false);

        if (result.Success) {
            TerminalHelper.WriteLine($"{TerminalColors.Success}任务 {taskId} 已完成{AnsiStyleEnumConstants.Reset}");
        } else if (result.ErrorMessage?.Contains("不存在", StringComparison.Ordinal) == true) {
            // 与其他子命令一致：按「未找到任务」反馈并给出下一步命令，而不是把服务层句式透出成另一种错误。
            TerminalHelper.WriteLine($"{TerminalColors.Error}未找到任务: {taskId}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}使用 /tasks list 查看任务列表{AnsiStyleEnumConstants.Reset}");
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}完成任务失败: {result.ErrorMessage}{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static async Task ListTodosAsync(ChatCommandContext context, string[] args) {
        if (RejectExtraArgs(args, 1, "/tasks todo")) return;

        var todoService = context.GetCommandServices().TodoService;
        if (todoService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}待办服务不可用{AnsiStyleEnumConstants.Reset}");
            return;
        }

        TerminalHelper.WriteLine("=== 待办事项 ===\n");

        var result = await todoService.ListTodosAsync(
            status: null,
            priority: null,
            includeCompleted: true,
            cancellationToken: context.CancellationToken).ConfigureAwait(false);

        if (!result.Success) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}获取待办列表失败{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (result.Todos.Count == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}暂无待办事项{AnsiStyleEnumConstants.Reset}");
            return;
        }

        foreach (var todo in result.Todos) {
            var todoStatus = TodoStatusExtensions.FromValue(todo.Status);
            var statusIcon = todoStatus switch {
                TodoStatus.Completed => "✓",
                TodoStatus.InProgress => "◐",
                _ => "○"
            };
            var statusColor = todoStatus switch {
                TodoStatus.Completed => TerminalColors.Success,
                TodoStatus.InProgress => TerminalColors.Warning,
                _ => TerminalColors.Muted
            };

            TerminalHelper.WriteLine($"{statusColor}{statusIcon} [{todo.Id}] {todo.Content}{AnsiStyleEnumConstants.Reset}");
            if (todo.Priority is not null)
                TerminalHelper.WriteLine($"    优先级: {todo.Priority}");
        }

        TerminalHelper.WriteLine($"\n{TerminalColors.Muted}共 {result.TotalCount} 项, 待处理 {result.PendingCount}, 已完成 {result.CompletedCount}{AnsiStyleEnumConstants.Reset}");
    }
}