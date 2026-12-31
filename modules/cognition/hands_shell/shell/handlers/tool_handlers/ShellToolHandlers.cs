namespace Tools.Handlers;

/// <summary>
/// Shell 执行工具处理器 — 提供 Bash 命令执行 + 后台任务管理
/// 通过中间件管道处理验证、分类、sed拦截、后台判断、执行、输出格式化
/// </summary>
[McpToolDispatch(ToolCategory.Shell)]
public partial class ShellToolHandlers : ShellToolBase {
    /// <summary>命令默认超时（毫秒）— 与 `timeout` 参数默认值一致；时长记忆以此为下限</summary>
    internal static readonly int DefaultTimeoutMs = FeatureFlagCatalog.GetInt("ShellToolHandlers.DefaultTimeoutMs"); // yaml默认 180000

    /// <summary>list 视图里托管任务最多列出的条数 — 宿主持有终态条目，长会话不做上限会淹没"正在跑"的那几条</summary>
    internal static readonly int MaxManagedTasksListed = FeatureFlagCatalog.GetInt("ShellToolHandlers.MaxManagedTasksListed"); // yaml默认 10

    private readonly MiddlewarePipeline<ShellPipelineContext> _pipeline;
    private readonly ISystemActuatorRegistry _registry;
    private readonly IFileSystem _fs;
    private readonly ILogger? _logger;
    private readonly IToolDurationHistory? _durationHistory;
    private readonly SessionToolMap? _toolMap;
    private readonly IToolTaskHost? _taskHost;

    /// <summary>
    /// 工具名称 — Bash
    /// </summary>
    public override string ToolName => ShellToolNameEnumConstants.Bash;

    /// <summary>
    /// 构造 Shell 工具处理器
    /// </summary>
    /// <param name="pipeline">中间件管道</param>
    /// <param name="registry">系统执行器注册表</param>
    /// <param name="fs">文件系统</param>
    /// <param name="logger">日志器（可选）</param>
    /// <param name="gateService">Shell 工具门控服务（可选）</param>
    /// <param name="watchdog">进程看护（可选）</param>
    /// <param name="durationHistory">命令历史耗时记忆（可选，ADR 0172：把"这类命令通常要多久"变成系统知识）</param>
    /// <param name="toolMap">会话工具生命周期表（可选，ADR 0172：list 视图据此带出仍在跑的进程）</param>
    /// <param name="taskHost">托管工具任务宿主（可选，ADR 0173：list 视图据此带出 <c>tooltask-*</c>，与 GUI 面板同一套状态词）</param>
    public ShellToolHandlers(
        MiddlewarePipeline<ShellPipelineContext> pipeline,
        ISystemActuatorRegistry registry,
        IFileSystem fs,
        ILogger? logger = null,
        IShellToolGateService? gateService = null,
        IShellProcessWatchdog? watchdog = null,
        IToolDurationHistory? durationHistory = null,
        SessionToolMap? toolMap = null,
        IToolTaskHost? taskHost = null)
        : base(gateService, watchdog) {
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _logger = logger;
        _durationHistory = durationHistory;
        _toolMap = toolMap;
        _taskHost = taskHost;
    }

    /// <summary>
    /// 执行 Bash 命令
    /// </summary>
    [McpTool(ShellToolNameEnumConstants.Bash, "Execute a Bash/CMD command. The description parameter briefly describes the command purpose", "execution")]
    public async Task<ToolResult> ShellExecuteAsync(
        [McpToolParameter("CMD command to execute. IMPORTANT: For search commands (rg/grep/find/ag), NEVER use --no-ignore/-u flags (bypasses .gitignore, may hang). NEVER search system root paths (C:\\, /, /home, C:\\Users). Always specify a project subdirectory as the search path.")] string command,
        [McpToolParameter("Brief description of the command purpose", Required = false)] string? description = null,
        [McpToolParameter("Timeout in milliseconds, default 180000ms (3 minutes)", Required = false, DefaultValue = "180000")] int? timeout = null,
        [McpToolParameter("Working directory, defaults to current directory", Required = false)] string? working_directory = null,
        [McpToolParameter("Run in background (do not wait for completion)", Required = false, DefaultValue = "false")] bool? run_in_background = null,
        [McpToolParameter("Enable auto-backgrounding on timeout", Required = false, DefaultValue = "true")] bool? auto_background = null,
        [McpToolParameter("Override sandbox mode for this command", Required = false, DefaultValue = "false")] bool? dangerously_disable_sandbox = null,
        [McpToolParameter("Confirmed command for MTP anti-char-loss two-round confirmation (second round only)", Required = false)] string? confirmed_command = null,
        [McpToolParameter("Argv hash for MTP anti-char-loss confirmation (second round, format: #xxxxxx)", Required = false)] string? argv_hash = null,
        CancellationToken cancellationToken = default,
        ToolProgressCallback? onProgress = null) {
        try {
            var actuator = _registry.Get(SystemActuatorKind.Bash);

            var workDir = string.IsNullOrEmpty(working_directory) ? SubAgentContext.GetEffectiveCwd(_fs.GetCurrentDirectory()) : working_directory;

            // ADR 0172 时长记忆：同类命令上次跑了多久是系统知识，不该依赖模型"还记得"——
            // 上下文压缩后仍能从落盘历史把默认 3 分钟抬到实际需要的 5 分钟
            var signature = _durationHistory is null || run_in_background == true
                ? null
                : ToolDurationHistory.Signature(command, workDir);
            var effectiveTimeout = ResolveEffectiveTimeout(timeout, signature);

            var context = new ShellPipelineContext {
                Command = command,
                Provider = actuator,
                Description = description,
                Timeout = effectiveTimeout,
                TimeoutPolicy = TimeoutPolicy,
                WorkingDirectory = workDir,
                Background = run_in_background,
                AutoBackground = auto_background,
                DangerouslyDisableSandbox = dangerously_disable_sandbox,
                ConfirmedCommand = confirmed_command,
                ArgvHash = ArgvHash.TryParse(argv_hash, out var argvHash) ? argvHash : ArgvHash.Empty,
                CancellationToken = cancellationToken,
                OnProgress = onProgress,
            };

            await _pipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
            RecordDuration(signature, context);

            var result = context.Result ?? ToolResultBuilder.PipelineNoResult();

            if (!ShellPathRetryHelper.IsPathError(result)) return result;

            var normalizedCommand = ShellPathRetryHelper.TryNormalizeCommand(command, toForwardSlash: true);
            if (normalizedCommand is null) return result;

            var retryContext = CreateRetryContext(normalizedCommand, context, timeout);

            await _pipeline.ExecuteAsync(retryContext, cancellationToken).ConfigureAwait(false);
            RecordDuration(signature, retryContext);

            var retryResult = retryContext.Result;
            return retryResult is not null && !retryResult.IsError ? retryResult : result;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult(ShellToolNameEnumConstants.Bash, ex, _logger, "command", command);
        }
    }

    private int? ResolveEffectiveTimeout(int? timeout, string? signature) {
        if (timeout is not null || _durationHistory is null || signature is null) {
            return timeout;
        }
        var effectiveTimeout = _durationHistory.SuggestTimeoutMs(signature, DefaultTimeoutMs);
        if (effectiveTimeout != DefaultTimeoutMs) {
            _logger?.LogInformation("[ShellToolHandlers] 按时长记忆抬高超时: {Signature} {Default}ms → {Effective}ms",
                signature, DefaultTimeoutMs, effectiveTimeout);
        }
        return effectiveTimeout;
    }

    private static ShellPipelineContext CreateRetryContext(
        string normalizedCommand,
        ShellPipelineContext original,
        int? timeout) {
        return new ShellPipelineContext {
            Command = normalizedCommand,
            Provider = original.Provider,
            Description = original.Description,
            Timeout = timeout,
            TimeoutPolicy = original.TimeoutPolicy,
            WorkingDirectory = original.WorkingDirectory,
            Background = original.Background,
            AutoBackground = original.AutoBackground,
            DangerouslyDisableSandbox = original.DangerouslyDisableSandbox,
            ConfirmedCommand = original.ConfirmedCommand,
            ArgvHash = original.ArgvHash,
            CancellationToken = original.CancellationToken,
            OnProgress = original.OnProgress,
        };
    }

    /// <summary>
    /// 记录一次命令真实耗时 — 只采信"前台跑完"的样本：后台化/中断的耗时不代表命令本身的时长
    /// </summary>
    /// <param name="signature">命令特征（null 表示本次不采样）</param>
    /// <param name="context">管道上下文</param>
    private void RecordDuration(string? signature, ShellPipelineContext context) {
        if (_durationHistory is null || signature is null)
            return;

        var execution = context.ExecutionResult;
        if (execution is null || execution.Interrupted || execution.BackgroundTaskId is not null)
            return;

        var elapsedMs = (int)execution.ExecutionTime.TotalMilliseconds;
        if (elapsedMs <= 0)
            return;

        _durationHistory.Record(signature, elapsedMs);
    }

    /// <summary>
    /// 获取后台任务状态
    /// </summary>
    [McpTool(ShellToolNameEnumConstants.ShellBackgroundGet, "Get background shell task status", "execution", ConcurrencySafe = true)]
    public async Task<ToolResult> ShellBackgroundGetAsync(
        [McpToolParameter("Task ID")] string task_id,
        CancellationToken cancellationToken = default) {
        try {
            if (string.IsNullOrWhiteSpace(task_id)) {
                var diag = BuildEmptyTaskIdDiagnostic();
                return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
            }

            var task = await _registry.GetTaskAsync(TaskId.From(task_id), cancellationToken).ConfigureAwait(false);

            if (task == null) {
                var diag = BuildTaskNotFoundDiagnostic(TaskId.From(task_id));
                return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
            }

            var response = new StringBuilder();
            response.AppendLine("Background task status");
            response.AppendLine();
            response.AppendLine($"Task ID: {task.TaskId}");
            response.AppendLine($"Command: {task.Command}");
            response.AppendLine($"Status: {FormatStatus(task.Status)}");
            response.AppendLine($"Created: {task.CreatedAt:yyyy-MM-dd HH:mm:ss}");

            if (task.StartedAt.HasValue)
                response.AppendLine($"Started: {task.StartedAt.Value:yyyy-MM-dd HH:mm:ss}");

            if (task.CompletedAt.HasValue)
                response.AppendLine($"Completed: {task.CompletedAt.Value:yyyy-MM-dd HH:mm:ss}");

            if (task.ExitCode.HasValue)
                response.AppendLine($"Exit code: {task.ExitCode}");

            if (!string.IsNullOrEmpty(task.ErrorMessage))
                response.AppendLine($"Error: {task.ErrorMessage}");

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("shell_background_get", ex, _logger, "task_id", task_id ?? "(null)");
        }
    }

    /// <summary>
    /// 列出所有后台任务
    /// </summary>
    [McpTool(ShellToolNameEnumConstants.ShellBackgroundList, "List all background shell tasks", "execution", ConcurrencySafe = true)]
    public async Task<ToolResult> ShellBackgroundListAsync(
        CancellationToken cancellationToken = default) {
        try {
            var tasks = await _registry.ListTasksAsync(cancellationToken).ConfigureAwait(false);

            var response = new StringBuilder();
            response.AppendLine($"Background tasks ({tasks.Count} total)");
            response.AppendLine();

            if (tasks.Count == 0) {
                response.AppendLine("No background tasks");
            } else {
                foreach (var task in tasks) {
                    var statusIcon = task.Status.ToStatusSymbol().ToValue();

                    response.AppendLine($"{statusIcon} [{task.TaskId}] {task.Command[..Math.Min(40, task.Command.Length)]}...");
                    response.AppendLine($"   Status: {FormatStatus(task.Status)} | Created: {task.CreatedAt:MM-dd HH:mm}");
                }
            }

            // ADR 0172 list 视图合并：registry 只认"已转后台"的任务，进程面（SessionToolMap）里还躺着
            // 没转后台、但仍在跑的命令 —— 主代理要一次看全，才能判断"现在到底有什么在占着机器"
            response.Append(FormatRunningProcessesSection(_toolMap, DateTime.UtcNow));

            // ADR 0173 统一 list 视图：托管工具任务既不在 registry 也不在进程面（它们跑在进程内的 Task 上，
            // 只有宿主知道），不列出来主代理会以为"已经没东西在跑"而重复发起同一个长跑调用
            response.Append(FormatManagedToolTasksSection(ManagedToolTasks()));

            // ADR 0172/0173 观测：计数是"决策权是否真的交回、工具有没有被托管"的客观证据
            response.AppendLine();
            response.AppendLine($"Background events: {BackgroundEventMetrics.FormatLine()}");
            // 按组比率是"预算该调哪一行"的唯一依据；形式为 超预算数/预算内调用数。
            // 分母只含 bounded 调用 —— control/sync/backend 不花预算，混进来会把比率稀释成假宽松
            response.Append($"Tool groups (over-budget/bounded, avg-wait): {BackgroundEventMetrics.FormatGroupsLine()}");

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("shell_background_list", ex, _logger);
        }
    }

    /// <summary>
    /// 进程面小节 — 仍在运行的工具子进程（含未转后台的），供 list 一次看全（ADR 0172）
    /// </summary>
    /// <param name="toolMap">会话工具生命周期表（null=未装配，输出为空串）</param>
    /// <param name="now">当前时刻</param>
    /// <returns>文本小节（无条目时为空串）</returns>
    internal static string FormatRunningProcessesSection(SessionToolMap? toolMap, DateTime now) {
        if (toolMap is null)
            return string.Empty;

        var running = toolMap.GetAll().Values.OrderBy(info => info.StartTime).ToList();
        if (running.Count == 0)
            return string.Empty;

        var builder = new StringBuilder();
        builder.AppendLine();
        builder.AppendLine($"Running tool processes ({running.Count})");
        foreach (var info in running) {
            // ADR 0177：主口径是活跃时长；墙钟多出来的一截如实标成"挂起"，别把睡着的 3 小时读成跑了 3 小时
            var active = toolMap.ActiveElapsed(info);
            var wall = now - info.StartTime;
            var suspended = wall > active ? wall - active : TimeSpan.Zero;
            var elapsed = (int)Math.Max(0, active.TotalSeconds);
            var suspendedNote = suspended >= FeatureFlagCatalog.GetTimeSpan("ShellToolHandlers.SuspendedThresholdMs")
                ? $"（挂起 {(int)suspended.TotalSeconds}s）"
                : string.Empty;
            var handle = info.BackgroundTaskId is { IsEmpty: false } taskId ? $" | task_id={taskId}" : string.Empty;
            builder.AppendLine($"- PID={info.ProcessId} {info.ToolName.Value} 活跃 {elapsed}s{suspendedNote}{handle}");
        }
        return builder.ToString();
    }

    /// <summary>
    /// 托管任务小节 — 与 GUI 运行面板同一套状态词（running/completed/failed/killed），
    /// 让"模型在 CLI 里看到的"和"用户在面板里看到的"指向同一件事（ADR 0173）
    /// <para>宿主会保留终态条目供 <c>tool_task_output</c> 取历史结果，长会话里可能越攒越多：
    /// 因此只列前 <see cref="MaxManagedTasksListed"/> 条，且运行中的排在前面 —— 这一节的用途是
    /// "现在有什么在占着机器"，不是完整审计。</para>
    /// </summary>
    /// <param name="tasks">宿主快照（null 或空视为无托管任务）</param>
    /// <returns>文本小节（无条目时为空串）</returns>
    internal static string FormatManagedToolTasksSection(IReadOnlyList<ToolTaskSnapshot>? tasks) {
        if (tasks is null || tasks.Count == 0)
            return string.Empty;

        var ordered = tasks
            .OrderBy(task => task.Status == ToolTaskStatus.Running ? 0 : 1)
            .ThenByDescending(task => task.StartedAt)
            .ToList();

        var builder = new StringBuilder();
        builder.AppendLine();
        builder.AppendLine($"Managed tool tasks ({tasks.Count})");
        foreach (var task in ordered.Take(MaxManagedTasksListed)) {
            builder.Append("- [").Append(task.TaskId).Append("] ").Append(task.ToolName)
                .Append("  ").Append(FormatTaskStatus(task.Status))
                .Append("  ").Append(FormatTaskElapsed(task.Elapsed));
            if (task.Status == ToolTaskStatus.Failed && task.Error is { Length: > 0 } error)
                builder.Append("  | ").Append(error.Length > 80 ? error[..80] + "…" : error);
            builder.AppendLine();
        }

        if (tasks.Count > MaxManagedTasksListed)
            builder.AppendLine($"- ... 其余 {tasks.Count - MaxManagedTasksListed} 个为更早的已结束任务");
        return builder.ToString();
    }

    /// <summary>
    /// 托管任务取数 — 列进程内全部，与 <c>tool_task_list</c> 默认口径一致。
    /// <para>不在这里按会话过滤：宿主登记用的会话 id 来自 Agent 选项，而工具执行侧能拿到的
    /// 环境会话 id（<c>SubAgentContext</c>）在独立宿主/直调路径下可能为空或不一致 —— 一旦不一致，
    /// 过滤就是"永远看不到"，比多看到几条更糟。多会话隔离由 GUI 面板（按 <c>SessionId</c> 取）负责。</para>
    /// </summary>
    private IReadOnlyList<ToolTaskSnapshot> ManagedToolTasks() =>
        _taskHost?.List() ?? Array.Empty<ToolTaskSnapshot>();

    /// <summary>托管任务状态 → 面板同一套状态词（词表见 <see cref="ToolTaskStatusWords"/>）</summary>
    private static string FormatTaskStatus(ToolTaskStatus status) => ToolTaskStatusWords.Panel(status);

    /// <summary>托管任务耗时短格式（与 GUI Detail 同一实现）</summary>
    private static string FormatTaskElapsed(TimeSpan elapsed) => ToolTaskStatusWords.Elapsed(elapsed);

    /// <summary>
    /// 获取后台任务输出
    /// </summary>
    [McpTool(ShellToolNameEnumConstants.ShellBackgroundOutput, "Get output of a background shell task. Blocks until the task finishes unless block=false; on timeout returns partial output plus retrieval_status without cancelling the task", "execution", ConcurrencySafe = true)]
    public async Task<ToolResult> ShellBackgroundOutputAsync(
        [McpToolParameter("Task ID")] string task_id,
        [McpToolParameter("Wait for the task to finish before returning (optional, default true)", Required = false, DefaultValue = "true")] bool? block = null,
        [McpToolParameter("Max wait in milliseconds when block=true (optional, default 30000, max 600000)", Required = false, DefaultValue = "30000")] int? timeout_ms = null,
        CancellationToken cancellationToken = default) {
        try {
            return await ReadBackgroundOutputAsync(_registry, TaskId.From(task_id), block, timeout_ms, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("shell_background_output", ex, _logger, "task_id", task_id ?? "(null)");
        }
    }

    /// <summary>
    /// 取消后台任务
    /// </summary>
    [McpTool(ShellToolNameEnumConstants.ShellBackgroundCancel, "Cancel a background shell task", "execution")]
    public async Task<ToolResult> ShellBackgroundCancelAsync(
        [McpToolParameter("Task ID")] string task_id,
        CancellationToken cancellationToken = default) {
        try {
            if (string.IsNullOrWhiteSpace(task_id)) {
                var diag = BuildEmptyTaskIdDiagnostic();
                return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
            }

            var cancelled = await _registry.CancelTaskAsync(TaskId.From(task_id), cancellationToken).ConfigureAwait(false);

            if (!cancelled) {
                var diag = BuildCancelFailedDiagnostic(TaskId.From(task_id));
                return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
            }

            return ToolResultBuilder.Success().WithText($"Task {task_id} cancelled").Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("shell_background_cancel", ex, _logger, "task_id", task_id ?? "(null)");
        }
    }

    /// <summary>
    /// 给仍在运行的工具续期 — 到期提示后的"还要跑"，避免主代理只能选择"重跑"（ADR 0172）
    /// </summary>
    [McpTool(ShellToolNameEnumConstants.ShellBackgroundExtend, "Extend the hard-limit deadline of a still-running tool (background task id or pid), so a long build is not killed and restarted", "execution")]
    public Task<ToolResult> ShellBackgroundExtendAsync(
        [McpToolParameter("Background task id (from <tool-expired> / shell_background_list)", Required = false)] string? task_id = null,
        [McpToolParameter("Process id for a foreground command that is still running", Required = false, DefaultValue = "0")] int? pid = null,
        [McpToolParameter("Minutes to extend, default 10", Required = false, DefaultValue = "10")] int? extend_minutes = null,
        CancellationToken cancellationToken = default) {
        try {
            if (string.IsNullOrWhiteSpace(task_id) && (pid is null || pid <= 0))
                return Task.FromResult(ToolResultBuilder.Error().WithText("task_id or pid is required").Build());

            if (_toolMap is null)
                return Task.FromResult(ToolResultBuilder.Error().WithText("Tool lifecycle map is not wired; cannot extend").Build());

            var minutes = extend_minutes is > 0 ? extend_minutes.Value : 10;
            var extended = _toolMap.TryExtend(TaskId.From(task_id), pid, TimeSpan.FromMinutes(minutes));
            if (!extended) {
                return Task.FromResult(ToolResultBuilder.Error()
                    .WithText($"No running tool matched (task_id={task_id ?? "-"}, pid={(pid is > 0 ? pid.Value : 0)}). Use shell_background_list to see what is running.")
                    .Build());
            }

            return Task.FromResult(ToolResultBuilder.Success()
                .WithText($"Extended by {minutes} minutes (task_id={task_id ?? "-"}, pid={(pid is > 0 ? pid.Value : 0)})")
                .Build());
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return Task.FromResult(ToolExceptionDiagnosticHelper.BuildErrorResult("shell_background_extend", ex, _logger, "task_id", task_id ?? "(null)"));
        }
    }

    /// <summary>
    /// 强制杀死所有运行中的后台任务
    /// </summary>
    [McpTool(ShellToolNameEnumConstants.ShellBackgroundKillAll, "Force kill ALL running background shell tasks and reclaim memory", "execution")]
    public async Task<ToolResult> ShellBackgroundKillAllAsync(
        CancellationToken cancellationToken = default) {
        try {
            var killedCount = await _registry.KillAllRunningAsync(cancellationToken).ConfigureAwait(false);

            return ToolResultBuilder.Success().WithText(killedCount > 0
                ? $"Killed {killedCount} running background task(s)"
                : "No running background tasks to kill").Build();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("shell_background_kill_all", ex, _logger);
        }
    }

    #region Private Methods

    private static string FormatStatus(TaskExecutionStatus status) {
        return status switch {
            TaskExecutionStatus.Pending => "Pending",
            TaskExecutionStatus.Running => "Running",
            TaskExecutionStatus.Completed => "Completed",
            TaskExecutionStatus.Failed => "Failed",
            TaskExecutionStatus.Cancelled => "Cancelled",
            _ => status.ToString()
        };
    }

    internal static ToolDiagnostic BuildEmptyTaskIdDiagnostic() =>
        ToolDiagnostic.Create(
            reason: "参数验证失败",
            formattedMessage: "task_id is required",
            details: [new DiagnosticDetail("field", "task_id")],
            suggestions: ["提供非空的 task_id 参数"]);

    internal static ToolDiagnostic BuildTaskNotFoundDiagnostic(TaskId taskId) =>
        ToolDiagnostic.Create(
            reason: "任务未找到",
            formattedMessage: $"Task not found: {taskId}",
            details: [new DiagnosticDetail("task_id", taskId.Value)],
            suggestions: ["使用 shell_background_list 查看所有后台任务"]);

    internal static ToolDiagnostic BuildCancelFailedDiagnostic(TaskId taskId) =>
        ToolDiagnostic.Create(
            reason: "取消任务失败",
            formattedMessage: $"Cannot cancel task {taskId} — task may not exist or already completed",
            details: [new DiagnosticDetail("task_id", taskId.Value)],
            suggestions: ["确认任务 ID 是否正确", "任务可能已完成或不存在"]);

    #endregion
}