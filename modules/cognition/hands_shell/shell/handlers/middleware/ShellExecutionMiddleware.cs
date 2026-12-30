namespace Tools.Shell;

/// <summary>
/// Shell 命令执行中间件 — 核心执行逻辑
/// 启动命令进程、注册后台化事件、注册前台任务、等待结果
/// </summary>
public sealed partial class ShellExecutionMiddleware : ServiceEntity, IShellMiddleware {

    /// <summary>
    /// 构造命令执行中间件
    /// </summary>
    /// <param name="registry">系统执行器注册表</param>
    /// <param name="foregroundTaskRegistry">前台任务注册表（可选）</param>
    /// <param name="logger">日志器（可选）</param>
    /// <param name="workflowConfig">工作流配置（可选 — 驱动 sandbox 门控）</param>
    /// <param name="sandboxManager">沙箱管理器（可选 — 提供运行期可用性）</param>
    public ShellExecutionMiddleware(
        ISystemActuatorRegistry registry,
        IForegroundTaskRegistry? foregroundTaskRegistry = null,
        ILogger<ShellExecutionMiddleware>? logger = null,
        IOptions<WorkflowConfig>? workflowConfig = null,
        ISandboxManager? sandboxManager = null) {
        _registry = registry;
        _foregroundTaskRegistry = foregroundTaskRegistry;
        _logger = logger;
        _workflowConfig = workflowConfig;
        _sandboxManager = sandboxManager;
    }
    private readonly ISystemActuatorRegistry _registry;
    private readonly IForegroundTaskRegistry? _foregroundTaskRegistry;
    private readonly ILogger<ShellExecutionMiddleware>? _logger;
    private readonly IOptions<WorkflowConfig>? _workflowConfig;
    private readonly ISandboxManager? _sandboxManager;

    /// <inheritdoc />
    public async Task InvokeAsync(ShellPipelineContext context, MiddlewareDelegate<ShellPipelineContext> next, CancellationToken ct) {
        // 全前台（ADR 0253）：auto_background 参数一并忽略，不自动转后台。
        var shouldAutoBackground = !JccExecutionMode.ForegroundTools
            && context.AutoBackground != false
            && SystemActuatorBackgroundConstants.IsAutoBackgroundAllowed(context.Command);
        var commandLine = CommandLine.From(context.Command);
        var sandboxDecision = ShellSandboxPolicy.Resolve(
            commandLine, context.DangerouslyDisableSandbox, _workflowConfig?.Value, _sandboxManager, context.WorkingDirectory);
        if (sandboxDecision.BlockedReason is { Length: > 0 } blockedReason) {
            _logger?.LogWarning("沙箱策略阻断执行: {Reason}", blockedReason);
            context.Result = ShellSandboxPolicy.BuildBlockedResult(sandboxDecision, commandLine);
            return;
        }
        if (sandboxDecision.WrapWarning is { Length: > 0 } warning) {
            _logger?.LogWarning("沙箱包装降级: {Warning}", warning);
        }

        var cmdContext = await context.Provider.StartWithBackgroundSupportAsync(
            sandboxDecision.Command.Value,
            context.OverrideTimeout ?? context.Timeout,
            context.WorkingDirectory,
            shouldAutoBackground: shouldAutoBackground,
            disableSandbox: sandboxDecision.DisableSandbox,
            cancellationToken: ct).ConfigureAwait(false);

        // ADR 0172: 把执行上下文交给管道，AbsoluteTimeoutMiddleware 到期时用它交权（转后台）而不是杀进程
        context.ExecutingContext = cmdContext;

        if (cmdContext is SystemActuatorCommandContext actuatorCtx) {
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件装配层：命令执行上下文与本次命令同生命周期，无需跨对象持有
            actuatorCtx.Backgrounded += (ctx, taskId) => {
                _ = _registry.RegisterContextAsync(ctx, context.WorkingDirectory, cancellationToken: default);
            };
#pragma warning restore JCC9313
        }

        _foregroundTaskRegistry?.Register(cmdContext);

        var progressType = context.Provider.Kind == SystemActuatorKind.PowerShell ? "ps_progress" : "bash_progress";
        try {
            await using var progressTimer = context.OnProgress is not null
                ? CreateProgressTimer(cmdContext, context.OnProgress, progressType, _logger)
                : null;

            var result = await cmdContext.ResultTask.ConfigureAwait(false);

            _foregroundTaskRegistry?.Unregister(cmdContext.TaskId);

            context.ExecutionResult = result;

            await next(context, ct).ConfigureAwait(false);
        } finally {
            // 转后台的命令所有权已移交注册表（Backgrounded 事件已 RegisterContextAsync）：
            // 此处 Dispose 会杀死仍在运行的进程，因此只在前台终止/完成时释放
            if (cmdContext.Status != SystemActuatorCommandStatus.Backgrounded)
                await cmdContext.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 创建进度报告定时器
    /// </summary>
    private static Timer CreateProgressTimer(ISystemActuatorCommandContext context, ToolProgressCallback onProgress, string progressType, ILogger<ShellExecutionMiddleware>? logger = null) {
        var startTime = Environment.TickCount64;
        var progressCounter = 0;

        return new Timer(_ => {
            try {
                if (context.Status != SystemActuatorCommandStatus.Running) return;

                var elapsedMs = Environment.TickCount64 - startTime;
                var currentOutput = context.GetCurrentStdout();
                var totalLines = currentOutput.Count(c => c == '\n') + 1;
                var totalBytes = Encoding.UTF8.GetByteCount(currentOutput);

                var lastLines = GetLastNLines(currentOutput, 5);
                var fullOutput = GetLastNLines(currentOutput, 100);

                onProgress(new ToolProgressData {
                    ProgressType = progressType,
                    ToolUseId = ToolUseId.From($"{progressType}-{progressCounter++}"),
                    Message = lastLines,
                    ElapsedTimeMs = elapsedMs,
                    Extra = new Dictionary<string, JsonElement> {
                        ["output"] = JsonSerializer.SerializeToElement(lastLines, ToolsJsonContext.Default.String),
                        ["fullOutput"] = JsonSerializer.SerializeToElement(fullOutput, ToolsJsonContext.Default.String),
                        ["totalLines"] = JsonSerializer.SerializeToElement(totalLines, ToolsJsonContext.Default.Int32),
                        ["totalBytes"] = JsonSerializer.SerializeToElement(totalBytes, ToolsJsonContext.Default.Int64),
                        ["taskId"] = JsonSerializer.SerializeToElement(context.TaskId, ToolsJsonContext.Default.String),
                    }
                });
            } catch (Exception ex) {
                logger?.LogWarning(ex, "进度报告发送失败");
            }
        }, null, TimeSpan.FromMilliseconds(SystemActuatorBackgroundConstants.ProgressThresholdMs), FeatureFlagCatalog.GetTimeSpan("ShellExecutionMiddleware.DurationMs"));
    }

    /// <summary>
    /// 获取字符串的最后 N 行
    /// </summary>
    private static string GetLastNLines(string text, int lineCount) {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var lines = text.Split('\n');
        if (lines.Length <= lineCount) return text.TrimEnd();

        var lastLines = lines[^lineCount..];
        return string.Join('\n', lastLines).TrimEnd();
    }
}
