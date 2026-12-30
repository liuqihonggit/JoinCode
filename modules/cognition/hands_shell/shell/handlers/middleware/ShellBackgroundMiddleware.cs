namespace Tools.Shell;

/// <summary>
/// Shell 后台任务中间件 — 对齐 TS spawnShellTask/LocalShellTask
/// 当 background=true 时，先启动 SystemActuatorCommandContext，再立即转后台并注册到后台任务服务
/// 统一走 SystemActuatorCommandContext 路径，复用溢出文件机制，不再独立启动新进程
/// </summary>
public sealed partial class ShellBackgroundMiddleware : ServiceEntity, IShellMiddleware {

    /// <summary>
    /// 构造后台任务中间件
    /// </summary>
    /// <param name="registry">系统执行器注册表</param>
    /// <param name="telemetryService">遥测服务（可选）</param>
    /// <param name="workflowConfig">工作流配置（可选 — 驱动 sandbox 门控）</param>
    /// <param name="sandboxManager">沙箱管理器（可选 — 提供运行期可用性）</param>
    /// <param name="buildQueueService">编译队列（可选 — 后台编译改走队列，DSG059）</param>
    /// <param name="subAgentContextAccessor">子代理上下文（可选 — 取提交者 agentId）</param>
    public ShellBackgroundMiddleware(
        ISystemActuatorRegistry registry,
        ITelemetryService? telemetryService = null,
        IOptions<WorkflowConfig>? workflowConfig = null,
        ISandboxManager? sandboxManager = null,
        IBuildQueueService? buildQueueService = null,
        ISubAgentContextAccessor? subAgentContextAccessor = null) {
        _registry = registry;
        _telemetryService = telemetryService;
        _workflowConfig = workflowConfig;
        _sandboxManager = sandboxManager;
        _buildQueueService = buildQueueService;
        _subAgentContextAccessor = subAgentContextAccessor;
    }
    private readonly ISystemActuatorRegistry _registry;
    private readonly ITelemetryService? _telemetryService;
    private readonly IOptions<WorkflowConfig>? _workflowConfig;
    private readonly ISandboxManager? _sandboxManager;
    private readonly IBuildQueueService? _buildQueueService;
    private readonly ISubAgentContextAccessor? _subAgentContextAccessor;

    /// <inheritdoc />

    /// <inheritdoc />
    public async Task InvokeAsync(ShellPipelineContext context, MiddlewareDelegate<ShellPipelineContext> next, CancellationToken ct) {
        // 全前台（ADR 0253）：run_in_background=true 一并忽略，按前台执行返回真实结果。
        if (context.Background != true || JccExecutionMode.ForegroundTools) {
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        if (await TryHandleBuildQueueAsync(context, ct).ConfigureAwait(false)) {
            return;
        }

        // 对齐 TS spawnShellTask: 先启动进程，再立即转后台
        var commandLine = CommandLine.From(context.Command);
        var sandboxDecision = ShellSandboxPolicy.Resolve(
            commandLine, context.DangerouslyDisableSandbox, _workflowConfig?.Value, _sandboxManager, context.WorkingDirectory);
        if (sandboxDecision.BlockedReason is { Length: > 0 }) {
            context.Result = ShellSandboxPolicy.BuildBlockedResult(sandboxDecision, commandLine);
            context.BackgroundResult = context.Result;
            return;
        }
        var cmdContext = await context.Provider.StartWithBackgroundSupportAsync(
            sandboxDecision.Command.Value,
            context.Timeout,
            context.WorkingDirectory,
            shouldAutoBackground: false,
            disableSandbox: sandboxDecision.DisableSandbox,
            cancellationToken: ct).ConfigureAwait(false);

        SystemActuatorBackgroundTaskInfo taskInfo;
        try {
            // 立即转后台 — 对齐 TS shellCommand.background(taskId)
            var taskId = cmdContext.TaskId;
            cmdContext.Background(taskId);

            // 注册到后台任务服务 — 输出通过 ISystemActuatorCommandContext.GetCurrentStdout() 获取
            // 所有权移交注册表：此处不得 Dispose，否则会取消进程等待并杀死仍在运行的后台进程
            taskInfo = await _registry.RegisterContextAsync(
                cmdContext, context.WorkingDirectory, ct).ConfigureAwait(false);
        } catch {
            await cmdContext.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        var shellType = context.Provider.Kind.Id;
        ToolTelemetryHelper.RecordToolCount(_telemetryService, "shell.execution.count", new Dictionary<string, string> { ["shell"] = shellType, ["operation"] = "background", ["result"] = "ok" });

        var response = new StringBuilder();
        response.AppendLine("Background task created");
        response.AppendLine($"Task ID: {taskInfo.TaskId}");
        response.AppendLine($"Command: {taskInfo.Command}");
        response.AppendLine();
        response.AppendLine("Use these commands to check task status:");
        response.AppendLine($"  - Get status: shell_background_get task_id=\"{taskInfo.TaskId}\"");
        response.AppendLine($"  - Get output: shell_background_output task_id=\"{taskInfo.TaskId}\"");
        response.AppendLine($"  - Cancel task: shell_background_cancel task_id=\"{taskInfo.TaskId}\"");

        context.BackgroundResult = ToolResultBuilder.Success().WithText(response.ToString()).Build();
        context.Result = context.BackgroundResult;
    }

    private async Task<bool> TryHandleBuildQueueAsync(ShellPipelineContext context, CancellationToken ct) {
        // 后台编译必须进队列（DSG059）：本中间件在编译拦截中间件之前且不调 next，
        // 放行就等于让 run_in_background 绕过编译队列与跨进程构建锁 —— 真机实测两个全量编译
        // 并发会互相清 artifacts/obj，把对方依赖的引用程序集删掉（CS0006）。
        var buildQueue = _buildQueueService;
        var coreCommand = string.Empty;
        var matchedBuild = JccFeatureFlags.BuildSingleEntryEnabled
            && buildQueue is not null
            && BuildCommandDetector.TryMatch(context.Command, out coreCommand);
        if (!matchedBuild || buildQueue is null) {
            return false;
        }

        var command = string.IsNullOrWhiteSpace(coreCommand) ? context.Command : coreCommand;
        var agentId = _subAgentContextAccessor?.Current?.AgentId ?? AgentId.From("main");
        var request = BuildRequest.Parse(command, context.WorkingDirectory) with { AgentId = agentId };
        var buildId = await buildQueue.SubmitAsync(request, ct).ConfigureAwait(false);
        var entry = buildQueue.GetBuild(buildId);

        var status = entry?.Status switch {
            BuildQueueEntryStatus.Completed => "已完成（源未变，命中结果缓存）",
            BuildQueueEntryStatus.Failed => "上次同命令失败（结果缓存）",
            BuildQueueEntryStatus.Building => "编译中",
            BuildQueueEntryStatus.Cancelling => "取消中",
            _ => "排队中",
        };

        var text = new StringBuilder();
        text.AppendLine($"后台编译已提交：{buildId}（{status}）");
        text.AppendLine($"Command: {command}");
        text.AppendLine();
        text.AppendLine("同一目标再提交会复用这个 build_id，不会重复编译。");
        text.AppendLine("Use these commands to check build status:");
        text.AppendLine("  - Get queue: build_queue_status");
        text.AppendLine($"  - Get output: build_output build_id=\"{buildId}\"");
        text.AppendLine($"  - Cancel build: build_cancel build_id=\"{buildId}\"");

        context.BackgroundResult = ToolResultBuilder.Success().WithText(text.ToString()).Build();
        context.Result = context.BackgroundResult;
        return true;
    }

}