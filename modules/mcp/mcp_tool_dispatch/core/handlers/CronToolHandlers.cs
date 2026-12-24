
namespace McpToolDispatch;

/// <summary>
/// 定时任务工具处理器 — 提供 cron 表达式驱动的定时任务创建、列表、删除和校验能力
/// </summary>
[McpToolDispatch(ToolCategory.Cron)]
public class CronToolHandlers {
    private static readonly int MaxTasks = FeatureFlagCatalog.GetInt("CronToolHandlers.MaxTasks"); // yaml默认 50

    private static readonly string[] CommonCronPatterns =
    new[] {
        CronPresetEnumConstants.Every5Minutes, CronPresetEnumConstants.Every15Minutes, CronPresetEnumConstants.Every30Minutes,
        CronPresetEnumConstants.EveryHour, CronPresetEnumConstants.Every6Hours, CronPresetEnumConstants.EveryDayAt9,
        CronPresetEnumConstants.EveryWeekdayAt9, CronPresetEnumConstants.EveryDayAtMidnight
     };

    private static readonly FrozenDictionary<string, string> CronHumanMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
        [CronPresetEnumConstants.Every5Minutes] = "every 5 minutes",
        [CronPresetEnumConstants.Every10Minutes] = "every 10 minutes",
        [CronPresetEnumConstants.Every15Minutes] = "every 15 minutes",
        [CronPresetEnumConstants.Every30Minutes] = "every 30 minutes",
        [CronPresetEnumConstants.EveryHour] = "every hour",
        [CronPresetEnumConstants.Every2Hours] = "every 2 hours",
        [CronPresetEnumConstants.Every6Hours] = "every 6 hours",
        [CronPresetEnumConstants.EveryDayAt9] = "every day at 9:00",
        [CronPresetEnumConstants.EveryDayAtMidnight] = "every day at midnight",
        [CronPresetEnumConstants.EveryWeekdayAt9] = "every weekday at 9:00",
        [CronPresetEnumConstants.EveryMondayAt9] = "every Monday at 9:00",
        [CronPresetEnumConstants.EveryMonthOnFirst] = "every month on the 1st",
    }.ToFrozenDictionary();

    private readonly ICronTaskStore _taskStore;
    private readonly ICronSchedulerRef? _schedulerRef;
    private readonly ISubAgentContextAccessor _subAgentContextAccessor;
    private readonly IClockService _clock;

    /// <summary>
    /// 初始化定时任务工具处理器
    /// </summary>
    /// <param name="taskStore">定时任务存储</param>
    /// <param name="schedulerRef">调度器引用，用于创建/删除任务后通知刷新（可选）</param>
    /// <param name="subAgentContextAccessor">子代理上下文访问器，用于获取当前 teammate 的 agentId（可选）</param>
    /// <param name="clock">时钟服务，用于计算下次运行时间（可选，默认系统时钟）</param>
    public CronToolHandlers(ICronTaskStore taskStore, ICronSchedulerRef? schedulerRef = null, ISubAgentContextAccessor? subAgentContextAccessor = null, IClockService? clock = null) {
        _taskStore = taskStore ?? throw new ArgumentNullException(nameof(taskStore));
        _schedulerRef = schedulerRef;
        _subAgentContextAccessor = subAgentContextAccessor ?? new SubAgentContextAccessor();
        _clock = clock ?? SystemClockService.Instance;
    }

    /// <summary>
    /// 创建按 cron 表达式指定间隔运行的定时任务
    /// </summary>
    /// <param name="cron">cron 表达式（5 字段：分 时 日 月 周，如 "0 9 * * *" 表示每天 9 点）</param>
    /// <param name="prompt">任务触发时执行的提示/指令</param>
    /// <param name="recurring">是否为循环任务（默认 true），设为 false 则为一次性任务</param>
    /// <param name="durable">是否持久化到磁盘（默认 false），会话级任务在会话结束后丢失</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具执行结果</returns>
    [McpTool(CronToolNameEnumConstants.CronCreate, "Create a scheduled task that runs at specified intervals using cron syntax", "cron")]
    public async Task<ToolResult> CreateCronTaskAsync(
        [McpToolParameter("Cron expression (5 fields: minute hour day month weekday, e.g. \"0 9 * * *\" for daily at 9am)")] string cron,
        [McpToolParameter("The prompt/instruction to execute when the task fires")] string prompt,
        [McpToolParameter("Whether this is a recurring task (default: true). Set to false for one-shot tasks.", Required = false)] bool? recurring = true,
        [McpToolParameter("Whether to persist the task to disk (default: false). Session-only tasks are lost when the session ends.", Required = false)] bool? durable = false,
        CancellationToken cancellationToken = default) {
        var inputError = ValidateCronInputs(cron, prompt);
        if (inputError is not null) return inputError;

        var isRecurring = recurring ?? true;
        var isDurable = durable ?? false;

        // 对齐 TS: teammate 不允许创建 durable 任务 — teammate 不跨会话持久化
        var agentId = _subAgentContextAccessor.Current?.AgentId;
        if (agentId is not null && isDurable) {
            return ToolResultBuilder.Error()
                .WithText("Sub-agents cannot create durable (persisted) cron tasks. Durable tasks persist across sessions but sub-agents do not.")
                .Build();
        }

        var nextRun = CronJitterHelper.NextCronRunMs(cron, _clock.GetUtcNowOffset().ToUnixTimeMilliseconds());
        if (nextRun == null) {
            return ToolResultBuilder.Error()
                .WithText($"Cron expression \"{cron}\" does not match any date in the next year. Please verify the expression is correct.")
                .Build();
        }

        var existingTasks = await _taskStore.GetAllTasksAsync(cancellationToken).ConfigureAwait(false);
        if (existingTasks.Count >= MaxTasks) {
            return ToolResultBuilder.Error()
                .WithText($"Maximum number of scheduled tasks reached ({MaxTasks}). Delete existing tasks before creating new ones.")
                .Build();
        }

        var request = new CreateCronTaskRequest {
            CronExpression = cron,
            Prompt = prompt,
            IsRecurring = isRecurring,
            IsDurable = isDurable,
            AgentId = agentId, // 对齐 TS: 传入 teammate 的 agentId
        };

        var task = await _taskStore.AddTaskAsync(request, cancellationToken).ConfigureAwait(false);

        // 对齐 TS: 创建后通知调度器刷新 — CronScheduler 的 Timer 会在下一个 tick 检测到新任务
        _schedulerRef?.NotifyTaskChanged();

        return BuildCreateCronResponse(task, cron, isRecurring, isDurable, agentId, nextRun);
    }

    private static ToolResult? ValidateCronInputs(string cron, string prompt) {
        if (!CronExpressionParser.IsValid(cron)) {
            return ToolResultBuilder.Error()
                .WithText($"Invalid cron expression: {cron}\nFormat: minute hour day month weekday\nExamples: \"0 9 * * *\" (daily 9am), \"0 */6 * * *\" (every 6h), \"0 9 * * 1-5\" (weekdays 9am)")
                .Build();
        }

        if (string.IsNullOrWhiteSpace(prompt)) {
            return ToolResultBuilder.Error()
                .WithText("prompt cannot be empty")
                .Build();
        }
        return null;
    }

    private static ToolResult BuildCreateCronResponse(
        CronTask task, string cron, bool isRecurring, bool isDurable, AgentId? agentId, long? nextRun) {
        var humanSchedule = CronToHuman(cron);
        var response = new StringBuilder();
        response.Append($"Created scheduled task {task.Id}: {humanSchedule} ({(isRecurring ? "recurring" : "one-shot")})");

        if (isDurable) {
            response.Append(" [persisted to disk]");
        } else {
            response.Append(" [session-only]");
        }

        if (agentId is not null) {
            response.Append($" [agent: {agentId}]");
        }

        if (nextRun != null) {
            var nextTime = DateTimeOffset.FromUnixTimeMilliseconds(nextRun.Value).ToLocalTime();
            response.AppendLine();
            response.Append($"Next run: {nextTime:yyyy-MM-dd HH:mm}");
        }

        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 列出所有定时任务
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具执行结果</returns>
    [McpTool(CronToolNameEnumConstants.CronList, "List all scheduled tasks", "cron")]
    public async Task<ToolResult> ListCronTasksAsync(
        CancellationToken cancellationToken = default) {
        var agentId = _subAgentContextAccessor.Current?.AgentId;
        var tasks = agentId is not null
            ? await _taskStore.GetTasksByAgentIdAsync(agentId.Value, cancellationToken).ConfigureAwait(false)
            : await _taskStore.GetAllTasksAsync(cancellationToken).ConfigureAwait(false);

        if (tasks.Count == 0) {
            return ToolResultBuilder.Success()
                .WithText("No scheduled tasks")
                .Build();
        }

        var response = new StringBuilder();
        response.AppendLine($"Scheduled Tasks ({tasks.Count})");
        response.AppendLine();

        foreach (var task in tasks.OrderBy(t => t.CreatedAt)) {
            var humanSchedule = CronToHuman(task.CronExpression);
            var promptDisplay = task.Prompt.Length > 80
                ? string.Concat(task.Prompt.AsSpan(0, 77), "...")
                : task.Prompt;

            var durability = task.IsDurable ? "persisted" : "session-only";
            var type = task.IsRecurring ? "recurring" : "one-shot";
            var owner = task.AgentId is not null ? $" [agent: {task.AgentId}]" : "";

            response.AppendLine($"{task.Id} — {humanSchedule} ({type}) [{durability}]{owner}: {promptDisplay}");
        }

        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 按 ID 删除定时任务
    /// </summary>
    /// <param name="task_id">要删除的定时任务 ID</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具执行结果</returns>
    [McpTool(CronToolNameEnumConstants.CronDelete, "Delete a scheduled task by ID", "cron")]
    public async Task<ToolResult> DeleteCronTaskAsync(
        [McpToolParameter("The ID of the scheduled task to delete")] string task_id,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(task_id)) {
            return ToolResultBuilder.Error()
                .WithText("task_id cannot be empty")
                .Build();
        }

        var task = await _taskStore.GetTaskByIdAsync(task_id, cancellationToken).ConfigureAwait(false);
        if (task is null) {
            return ToolResultBuilder.Error()
                .WithText($"Scheduled task {task_id} not found")
                .Build();
        }

        // 对齐 TS: teammate 只能删除自己的 cron 任务 — 校验所有权
        var agentId = _subAgentContextAccessor.Current?.AgentId;
        if (agentId is not null && task.AgentId != agentId) {
            return ToolResultBuilder.Error()
                .WithText($"Cannot delete cron job '{task_id}': owned by another agent")
                .Build();
        }

        await _taskStore.RemoveTasksAsync([task_id], cancellationToken).ConfigureAwait(false);

        // 对齐 TS: 删除后通知调度器刷新
        _schedulerRef?.NotifyTaskChanged();

        return ToolResultBuilder.Success()
            .WithText($"Cancelled job {task_id}")
            .Build();
    }

    /// <summary>
    /// 校验 cron 表达式并显示解析后的各字段
    /// </summary>
    /// <param name="cron">要校验的 cron 表达式</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具执行结果</returns>
    [McpTool(CronToolNameEnumConstants.CronValidate, "Validate a cron expression and show its parsed fields", "cron")]
    public Task<ToolResult> ValidateCronExpressionAsync(
        [McpToolParameter("Cron expression to validate")] string cron,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(cron)) {
            return Task.FromResult(ToolResultBuilder.Error()
                .WithText("cron cannot be empty")
                .Build());
        }

        var fields = CronExpressionParser.Parse(cron);
        if (fields == null) {
            return Task.FromResult(ToolResultBuilder.Error()
                .WithText($"Invalid cron expression: {cron}\n\nFormat: minute hour day month weekday\nExamples:\n- \"0 9 * * *\" daily at 9am\n- \"0 */6 * * *\" every 6 hours\n- \"0 9 * * 1-5\" weekdays at 9am")
                .Build());
        }

        var humanSchedule = CronToHuman(cron);
        var response = new StringBuilder();
        response.AppendLine($"Valid cron expression: {humanSchedule}");
        response.AppendLine();
        response.AppendLine($"Parsed fields:");
        response.AppendLine($"  Minute: {string.Join(",", fields.Minute)}");
        response.AppendLine($"  Hour: {string.Join(",", fields.Hour)}");
        response.AppendLine($"  Day: {string.Join(",", fields.DayOfMonth)}");
        response.AppendLine($"  Month: {string.Join(",", fields.Month)}");
        response.AppendLine($"  Weekday: {string.Join(",", fields.DayOfWeek)}");

        var nextRun = CronJitterHelper.NextCronRunMs(cron, _clock.GetUtcNowOffset().ToUnixTimeMilliseconds());
        if (nextRun != null) {
            var nextTime = DateTimeOffset.FromUnixTimeMilliseconds(nextRun.Value).ToLocalTime();
            response.AppendLine();
            response.AppendLine($"Next run: {nextTime:yyyy-MM-dd HH:mm}");
        }

        return Task.FromResult(ToolResultBuilder.Success()
            .WithText(response.ToString())
            .Build());
    }

    private static string CronToHuman(string cron) {
        if (CronHumanMap.TryGetValue(cron, out var human)) {
            return human;
        }

        var parts = cron.Split(' ');
        if (parts.Length != 5) return cron;

        var sb = new StringBuilder();

        if (parts[0].StartsWith("*/")) {
            sb.Append($"every {parts[0][2..]} minutes");
        } else if (parts[1].StartsWith("*/")) {
            sb.Append($"every {parts[1][2..]} hours");
        } else if (parts[2] == "*" && parts[3] == "*" && parts[4] == "*") {
            sb.Append($"daily at {parts[1]}:{parts[0].PadLeft(2, '0')}");
        } else {
            sb.Append(cron);
        }

        return sb.ToString();
    }
}