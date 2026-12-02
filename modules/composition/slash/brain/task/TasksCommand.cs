namespace JoinCode.ChatCommands;

/// <summary>
/// /tasks 命令 — 列出和管理后台任务，支持 kill/detail/create/update/complete/todo 等操作。
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Tasks, Description = "列出和管理后台任务", Usage = "/tasks [kill|detail|create|update|complete|todo]", Category = ChatCommandCategory.Task, Aliases = ["task", "bashes"], ExposeToMcp = true)]
[ChatCommandArg("action", Type = "string", Description = "任务操作", Enum = new[] { "kill", "detail", "create", "update", "complete", "todo" })]
public sealed class TasksCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /tasks 命令，根据子操作分发到对应的后台任务管理逻辑。
    /// </summary>
    /// <param name="context">命令执行上下文。</param>
    /// <returns>命令执行结果。</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        var action = args.Length > 0 ? args[0].ToLowerInvariant() : null;

        if (action is null) {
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
            TerminalHelper.WriteLine("可用操作: kill, detail, create, update, complete, todo");
            break;
        }

        return ChatCommandResult.Continue();
    }

    private static async Task ListBackgroundTasksAsync(ChatCommandContext context) {
        var allTasks = new List<(string Id, string Type, string Description, string Status)>();

        var shellService = ChatCommandBase.GetService<ISystemActuatorRegistry>(context, typeof(ISystemActuatorRegistry));
        if (shellService is not null) {
            var tasks = await shellService.ListTasksAsync(context.CancellationToken).ConfigureAwait(false);
            var running = tasks.Where(t => t.Status == TaskExecutionStatus.Running || t.Status == TaskExecutionStatus.Pending).ToList();
            foreach (var t in running) {
                var status = t.Status == TaskExecutionStatus.Running ? "运行中" : "等待中";
                allTasks.Add((t.TaskId, "Shell", t.Command, status));
            }
        }

        var agentCoordinator = ChatCommandBase.GetService<IAgentService>(context, typeof(IAgentService));
        if (agentCoordinator is not null) {
            var agents = await agentCoordinator.GetRunningAgentsAsync(context.CancellationToken).ConfigureAwait(false);
            foreach (var a in agents) {
                allTasks.Add((a.Id, "Agent", a.DisplayName ?? a.Variant?.ToValue() ?? a.Role.ToValue() ?? "Unknown", "运行中"));
            }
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

    private static async Task KillTaskAsync(ChatCommandContext context, string[] args) {
        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /tasks kill <id>{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var taskId = args[1];

        var shellService = ChatCommandBase.GetService<ISystemActuatorRegistry>(context, typeof(ISystemActuatorRegistry));
        if (shellService is not null) {
            var cancelled = await shellService.CancelTaskAsync(taskId, context.CancellationToken).ConfigureAwait(false);
            if (cancelled) {
                TerminalHelper.WriteLine($"{TerminalColors.Success}已停止 Shell 任务: {taskId}{AnsiStyleEnumConstants.Reset}");
                await NotifyUserCancelledAsync(context, "shell", taskId).ConfigureAwait(false);
                return;
            }
        }

        var agentCoordinator = ChatCommandBase.GetService<IAgentService>(context, typeof(IAgentService));
        if (agentCoordinator is not null) {
            var stopped = await agentCoordinator.StopAgentAsync(taskId, context.CancellationToken).ConfigureAwait(false);
            if (stopped) {
                TerminalHelper.WriteLine($"{TerminalColors.Success}已停止 Agent: {taskId}{AnsiStyleEnumConstants.Reset}");
                return;
            }
        }

        var taskService = context.GetCommandServices().TaskService;
        if (taskService is not null) {
            var result = await taskService.StopTaskAsync(taskId, reason: "Killed by /tasks kill", cancellationToken: context.CancellationToken).ConfigureAwait(false);
            if (result.Success) {
                TerminalHelper.WriteLine($"{TerminalColors.Success}已停止任务: {taskId}{AnsiStyleEnumConstants.Reset}");
                return;
            }
        }

        TerminalHelper.WriteLine($"{TerminalColors.Error}未找到任务: {taskId}{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 回灌"用户在前台取消了后台任务"给主代理（ADR 0172 / ADR 0175）
    /// <para>停止成功只说明进程被杀掉；主代理若不知道，仍会继续等一个不会出结果的任务。
    /// 空闲时唤醒开轮，运行中进注入邮箱；没有唤醒目标时用邮箱保底。</para>
    /// </summary>
    /// <param name="context">命令上下文（提供会话 ID 与服务容器）。</param>
    /// <param name="kind">任务类别（shell / fork / teammate）。</param>
    /// <param name="taskId">任务标识。</param>
    private static async Task NotifyUserCancelledAsync(ChatCommandContext context, string kind, string taskId) {
        if (context.SessionId is not { Length: > 0 } sessionId)
            return;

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

        var taskId = args[1];

        var shellService = ChatCommandBase.GetService<ISystemActuatorRegistry>(context, typeof(ISystemActuatorRegistry));
        if (shellService is not null) {
            var task = await shellService.GetTaskAsync(taskId, context.CancellationToken).ConfigureAwait(false);
            if (task is not null) {
                await RenderShellTaskDetailAsync(shellService, task, taskId, context.CancellationToken).ConfigureAwait(false);
                return;
            }
        }

        var taskService = context.GetCommandServices().TaskService;
        if (taskService is not null) {
            var task = await taskService.GetTaskAsync(taskId, context.CancellationToken).ConfigureAwait(false);
            if (task is not null) {
                RenderTaskServiceDetail(task);
                return;
            }
        }

        TerminalHelper.WriteLine($"{TerminalColors.Error}未找到任务: {taskId}{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>
    /// 渲染 Shell 任务详情 — 对齐 TS bashes.tsx 中的任务详情展示
    /// </summary>
    private static async Task RenderShellTaskDetailAsync(ISystemActuatorRegistry shellService, SystemActuatorBackgroundTaskInfo task, string taskId, CancellationToken ct) {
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
        TerminalHelper.WriteLine($"  优先级: {task.Priority}");
        if (task.Assignee is not null)
            TerminalHelper.WriteLine($"  负责人: {task.Assignee}");
    }

    private static async Task CreateTaskAsync(ChatCommandContext context, string[] args) {
        var taskService = context.GetCommandServices().TaskService;
        if (taskService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}任务服务不可用{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (args.Length < 2) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /tasks create <标题> [--priority <high|medium|low>] [--assignee <负责人>]{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var title = string.Join(" ", args[1..]);
        var priority = "medium";
        string? assignee = null;

        for (var i = 1; i < args.Length; i++) {
            if (args[i] == "--priority" && i + 1 < args.Length) {
                priority = args[i + 1];
                i++;
            } else if (args[i] == "--assignee" && i + 1 < args.Length) {
                assignee = args[i + 1];
                i++;
            }
        }

        title = title.Replace($"--priority {priority}", "").Replace($"--assignee {assignee}", "").Trim();

        if (string.IsNullOrWhiteSpace(title)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}标题不能为空{AnsiStyleEnumConstants.Reset}");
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

        if (result.Success) {
            TerminalHelper.WriteLine($"{TerminalColors.Success}创建任务成功{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"  ID: {result.Data?.Id}");
            TerminalHelper.WriteLine($"  标题: {result.Data?.Title}");
            TerminalHelper.WriteLine($"  优先级: {priority}");
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}创建任务失败: {result.ErrorMessage}{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static async Task UpdateTaskAsync(ChatCommandContext context, string[] args) {
        var taskService = context.GetCommandServices().TaskService;
        if (taskService is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}任务服务不可用{AnsiStyleEnumConstants.Reset}");
            return;
        }

        if (args.Length < 3) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}用法: /tasks update <id> [--title <新标题>] [--status <新状态>] [--priority <新优先级>]{AnsiStyleEnumConstants.Reset}");
            return;
        }

        var taskId = args[1];
        string? newTitle = null;
        string? newStatus = null;
        string? newPriority = null;

        for (var i = 2; i < args.Length; i++) {
            if (args[i] == "--title" && i + 1 < args.Length) {
                newTitle = args[i + 1];
                i++;
            } else if (args[i] == "--status" && i + 1 < args.Length) {
                newStatus = args[i + 1];
                i++;
            } else if (args[i] == "--priority" && i + 1 < args.Length) {
                newPriority = args[i + 1];
                i++;
            }
        }

        var result = await taskService.UpdateTaskAsync(
            new UpdateTaskRequest {
                TaskId = taskId,
                Title = newTitle,
                Status = newStatus,
                Priority = newPriority,
            },
            cancellationToken: context.CancellationToken).ConfigureAwait(false);

        if (result.Success) {
            TerminalHelper.WriteLine($"{TerminalColors.Success}更新任务 {taskId} 成功{AnsiStyleEnumConstants.Reset}");
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}更新任务失败: {result.ErrorMessage}{AnsiStyleEnumConstants.Reset}");
        }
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

        var taskId = args[1];

        var result = await taskService.UpdateTaskAsync(
            new UpdateTaskRequest {
                TaskId = taskId,
                Status = TodoStatus.Completed.ToValue(),
            },
            cancellationToken: context.CancellationToken).ConfigureAwait(false);

        if (result.Success) {
            TerminalHelper.WriteLine($"{TerminalColors.Success}任务 {taskId} 已完成{AnsiStyleEnumConstants.Reset}");
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}完成任务失败: {result.ErrorMessage}{AnsiStyleEnumConstants.Reset}");
        }
    }

    private static async Task ListTodosAsync(ChatCommandContext context, string[] args) {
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