namespace Tools.Handlers;

/// <summary>
/// 超时续期工具处理器 — ToolKind.OnError，仅在工具执行超时失败时动态注入
/// 不出现在首次系统提示词中，仅在 OnErrorToolInjectionMiddleware 检测到超时错误后注入
/// 提供 resume/continue/stop 三个工具，形成纵深防御 Layer 2+3
/// </summary>
[McpToolDispatch(ToolCategory.ErrorRecovery, Kind = ToolKind.OnError)]
public class TimeoutRecoveryToolHandlers {
    private readonly LongRunningTaskRegistry _taskRegistry;
    private readonly ILogger<TimeoutRecoveryToolHandlers>? _logger;

    /// <summary>
    /// 构造超时续期处理器
    /// </summary>
    /// <param name="taskRegistry">长时间任务注册表，跟踪续期任务状态</param>
    /// <param name="logger">可选日志记录器</param>
    public TimeoutRecoveryToolHandlers(LongRunningTaskRegistry taskRegistry, ILogger<TimeoutRecoveryToolHandlers>? logger = null) {
        _taskRegistry = taskRegistry ?? throw new ArgumentNullException(nameof(taskRegistry));
        _logger = logger;
    }

    /// <summary>
    /// 恢复超时任务 — 以10分钟（可配置）超时重新执行命令
    /// GroupName="Bash" 和 "PowerShell" 表示当 Bash/PowerShell 工具超时时精准推荐
    /// </summary>
    [McpTool(SystemToolNameEnumConstants.ResumeTimedOutTask, "恢复因超时被终止的命令，以更长超时重新执行", "error_recovery",
        Kind = JoinCode.Abstractions.Attributes.ToolKindEnumConstants.OnError, GroupName = ShellToolNameEnumConstants.Bash)]
    public async Task<ToolResult> ResumeTimedOutTaskAsync(
        [McpToolParameter("原始命令", Required = true)] string original_command,
        [McpToolParameter("原始工具名称 (Bash/PowerShell)", Required = true)] string original_tool,
        [McpToolParameter("续期超时分钟数 (默认10)", Required = false, DefaultValue = "10")] int? timeout_minutes = 10,
        [McpToolParameter("工作目录", Required = false)] string? working_directory = null,
        CancellationToken ct = default) {
        try {
            var timeoutMin = timeout_minutes is null or <= 0 ? 10 : timeout_minutes.Value;

            _logger?.LogInformation("恢复超时任务: tool={Tool}, timeout={Min}min, command={Cmd}", original_tool, timeoutMin, original_command);

            var result = await _taskRegistry.StartTaskAsync(original_command, original_tool, working_directory, Duration.FromMinutes(timeoutMin), ct).ConfigureAwait(false);

            return BuildResult(result, original_command);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult(SystemToolNameEnumConstants.ResumeTimedOutTask, ex, _logger, "original_command", original_command, "original_tool", original_tool);
        }
    }

    /// <summary>
    /// 继续等待运行中的任务 — 以10分钟（可配置）超时再次执行同一命令
    /// </summary>
    [McpTool("continue_long_running_task", "继续等待长时间运行的任务，以指定超时再次执行", "error_recovery",
        Kind = JoinCode.Abstractions.Attributes.ToolKindEnumConstants.OnError, GroupName = ShellToolNameEnumConstants.Bash)]
    public async Task<ToolResult> ContinueLongRunningTaskAsync(
        [McpToolParameter("任务ID", Required = true)] string task_id,
        [McpToolParameter("额外等待分钟数 (默认10)", Required = false, DefaultValue = "10")] int? additional_minutes = 10,
        CancellationToken ct = default) {
        try {
            var additionalMin = additional_minutes is null or <= 0 ? 10 : additional_minutes.Value;

            _logger?.LogInformation("继续长期任务: taskId={Id}, additional={Min}min", task_id, additionalMin);

            var result = await _taskRegistry.ContinueTaskAsync(TaskId.From(task_id), Duration.FromMinutes(additionalMin), ct).ConfigureAwait(false);

            var task = _taskRegistry.GetTask(TaskId.From(task_id));
            return BuildResult(result, task?.Command ?? "(unknown)");
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("continue_long_running_task", ex, _logger, "task_id", task_id);
        }
    }

    /// <summary>
    /// 终止运行中的任务
    /// </summary>
    [McpTool("stop_long_running_task", "终止长时间运行的任务", "error_recovery",
        Kind = JoinCode.Abstractions.Attributes.ToolKindEnumConstants.OnError, GroupName = ShellToolNameEnumConstants.Bash)]
    public Task<ToolResult> StopLongRunningTaskAsync(
        [McpToolParameter("任务ID", Required = true)] string task_id,
        CancellationToken ct = default) {
        try {
            var stopResult = _taskRegistry.StopTaskWithResult(TaskId.From(task_id));
            if (stopResult.State == LongRunningTaskState.Stopped) {
                return Task.FromResult(ToolResultBuilder.Success().WithText($"任务 {task_id} 已终止。").Build());
            }

            return Task.FromResult(ToolResultBuilder.Success().WithText($"任务 {task_id} 不存在或已完成。").Build());
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return Task.FromResult(ToolExceptionDiagnosticHelper.BuildErrorResult("stop_long_running_task", ex, _logger, "task_id", task_id));
        }
    }

    private static ToolResult BuildResult(LongRunningTaskResult result, string command) => result.State switch {
        LongRunningTaskState.Completed => BuildCompletedResult(result),
        LongRunningTaskState.Failed => BuildFailedResult(result, command),
        LongRunningTaskState.TimedOut => BuildTimedOutResult(result, command),
        LongRunningTaskState.Stopped => BuildStoppedResult(result),
        LongRunningTaskState.NotFound => BuildNotFoundResult(result),
        LongRunningTaskState.MaxRetriesExceeded => BuildMaxRetriesExceededResult(result, command),
        LongRunningTaskState.InvalidState => BuildInvalidStateResult(result),
        _ => BuildUnknownStateResult(result)
    };

    private static ToolResult BuildStoppedResult(LongRunningTaskResult result) {
        var sb = new StringBuilder(128);
        sb.AppendLine($"## 任务已终止");
        sb.AppendLine(result.Stderr);
        return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
    }

    private static ToolResult BuildInvalidStateResult(LongRunningTaskResult result) {
        var sb = new StringBuilder(128);
        sb.AppendLine("## 操作被拒绝");
        sb.AppendLine(result.Stderr);
        return ToolResultBuilder.Error().WithText(sb.ToString())
            .WithDiagnostic(ToolDiagnostic.Create(
                reason: "任务状态不允许操作",
                formattedMessage: $"Invalid task state for operation: {result.Stderr}",
                details: [new DiagnosticDetail("task_id", result.TaskId.Value)]))
            .Build();
    }

    private static ToolResult BuildCompletedResult(LongRunningTaskResult result) {
        var sb = new StringBuilder(512);
        sb.AppendLine($"## 任务完成 (耗时 {result.Elapsed.TotalSeconds:F1}s)");
        sb.AppendLine();
        if (!string.IsNullOrEmpty(result.Stdout))
            sb.AppendLine(result.Stdout);
        if (!string.IsNullOrEmpty(result.Stderr)) {
            sb.AppendLine();
            sb.AppendLine("### stderr");
            sb.AppendLine(result.Stderr);
        }
        return ToolResultBuilder.Success().WithText(sb.ToString()).Build();
    }

    private static ToolResult BuildFailedResult(LongRunningTaskResult result, string command) {
        var sb = new StringBuilder(512);
        sb.AppendLine($"## 任务失败 (退出码 {result.ExitCode}, 耗时 {result.Elapsed.TotalSeconds:F1}s)");
        sb.AppendLine();
        sb.AppendLine($"**命令**: `{command}`");
        if (!string.IsNullOrEmpty(result.Stderr)) {
            sb.AppendLine();
            sb.AppendLine(result.Stderr);
        }
        return ToolResultBuilder.Error().WithText(sb.ToString())
            .WithDiagnostic(BuildTaskFailedDiagnostic(command, result.ExitCode ?? -1)).Build();
    }

    private static ToolResult BuildTimedOutResult(LongRunningTaskResult result, string command) {
        var sb = new StringBuilder(512);
        sb.AppendLine($"## 任务再次超时 (已运行 {result.Elapsed.TotalMinutes:F1}min, 第 {result.RetryCount} 次续期)");
        sb.AppendLine();
        sb.AppendLine($"**命令**: `{command}`");
        sb.AppendLine();
        sb.AppendLine($"任务在续期超时后仍未完成。可以：");
        sb.AppendLine($"- 调用 `continue_long_running_task` 继续等待（task_id: {result.TaskId}）");
        sb.AppendLine($"- 调用 `stop_long_running_task` 放弃此任务（task_id: {result.TaskId}）");
        sb.AppendLine($"- 检查命令是否正确，或拆分为更小的步骤");
        return ToolResultBuilder.Error().WithText(sb.ToString())
            .WithDiagnostic(BuildTimedOutDiagnostic(command, result.TaskId, result.RetryCount)).Build();
    }

    private static ToolResult BuildNotFoundResult(LongRunningTaskResult result) {
        var sb = new StringBuilder(128);
        sb.AppendLine($"## 任务不存在");
        sb.AppendLine(result.Stderr);
        return ToolResultBuilder.Error().WithText(sb.ToString())
            .WithDiagnostic(BuildTaskNotFoundDiagnostic()).Build();
    }

    private static ToolResult BuildMaxRetriesExceededResult(LongRunningTaskResult result, string command) {
        var sb = new StringBuilder(256);
        sb.AppendLine($"## 已达到最大续期次数 ({result.RetryCount})");
        sb.AppendLine();
        sb.AppendLine($"**命令**: `{command}`");
        sb.AppendLine();
        sb.AppendLine("任务已多次超时，建议：");
        sb.AppendLine("- 检查命令是否可以优化");
        sb.AppendLine("- 拆分为更小的步骤分别执行");
        sb.AppendLine("- 考虑在后台运行此任务");
        return ToolResultBuilder.Error().WithText(sb.ToString())
            .WithDiagnostic(BuildMaxRetriesExceededDiagnostic(command, result.RetryCount)).Build();
    }

    private static ToolResult BuildUnknownStateResult(LongRunningTaskResult result) {
        var unknownDiag = BuildUnknownStateDiagnostic(result.State.ToString());
        return ToolResultBuilder.Error().WithText(unknownDiag.FormattedMessage).WithDiagnostic(unknownDiag).Build();
    }

    internal static ToolDiagnostic BuildTaskFailedDiagnostic(string command, int exitCode) =>
        ToolDiagnostic.Create(
            reason: "任务失败",
            formattedMessage: $"Task failed with exit code {exitCode}",
            details:
            [
                new DiagnosticDetail("command", command),
                new DiagnosticDetail("exit_code", exitCode.ToString())
            ]);

    internal static ToolDiagnostic BuildTimedOutDiagnostic(string command, TaskId taskId, int retryCount) =>
        ToolDiagnostic.Create(
            reason: "任务超时",
            formattedMessage: $"Task timed out (retry #{retryCount})",
            details:
            [
                new DiagnosticDetail("command", command),
                new DiagnosticDetail("task_id", taskId.Value),
                new DiagnosticDetail("retry_count", retryCount.ToString())
            ],
            suggestions:
            [
                "调用 continue_long_running_task 继续等待",
                "调用 stop_long_running_task 放弃任务",
                "检查命令是否正确或拆分为更小步骤"
            ]);

    internal static ToolDiagnostic BuildTaskNotFoundDiagnostic() =>
        ToolDiagnostic.Create(
            reason: "任务不存在",
            formattedMessage: "Task not found");

    internal static ToolDiagnostic BuildMaxRetriesExceededDiagnostic(string command, int retryCount) =>
        ToolDiagnostic.Create(
            reason: "最大重试次数超出",
            formattedMessage: $"Max retries ({retryCount}) exceeded",
            details:
            [
                new DiagnosticDetail("command", command),
                new DiagnosticDetail("retry_count", retryCount.ToString())
            ],
            suggestions:
            [
                "检查命令是否可以优化",
                "拆分为更小的步骤分别执行",
                "考虑在后台运行此任务"
            ]);

    internal static ToolDiagnostic BuildUnknownStateDiagnostic(string state) =>
        ToolDiagnostic.Create(
            reason: "未知状态",
            formattedMessage: $"未知状态: {state}",
            details: [new DiagnosticDetail("state", state)]);
}