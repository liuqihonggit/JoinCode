namespace Tools.Shell;

/// <summary>
/// 绝对超时中间件 — 读取 ShellPipelineContext.TimeoutPolicy 强制截断超时上限
/// 替代 FixedTimeoutMiddleware(120s) 硬编码，由类继承体系（OneShotCommandGroup/LongRunningGroup）驱动
/// 位置：管道最前端，在 Validation 之前
/// 超时后设置 IsError=true 的 ToolResult，触发 OnErrorToolInjectionMiddleware 注入续期工具
/// 配置: ShellExecutionConfig.AbsoluteTimeoutSeconds 覆盖默认120s，0=禁用
/// </summary>
[Register(typeof(IShellMiddleware), ServiceLifetime.Singleton)]
public sealed partial class AbsoluteTimeoutMiddleware : ServiceEntity, IShellMiddleware {
    private readonly ShellExecutionConfig _config;
    private readonly SessionToolMap? _sessionToolMap;
    private readonly ILogger<AbsoluteTimeoutMiddleware>? _logger;

    /// <summary>
    /// 构造绝对超时中间件
    /// </summary>
    /// <param name="config">Shell 执行配置</param>
    /// <param name="sessionToolMap">session 级别工具生命周期 map（可选，注入后超时时杀死进程，ADR 0153 统一超时）</param>
    /// <param name="logger">日志器（可选）</param>
    public AbsoluteTimeoutMiddleware(ShellExecutionConfig config, SessionToolMap? sessionToolMap = null, ILogger<AbsoluteTimeoutMiddleware>? logger = null) {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _sessionToolMap = sessionToolMap;
        _logger = logger;
    }

    /// <inheritdoc />
    public ErrorBehavior OnError => ErrorBehavior.Continue;

    /// <inheritdoc />
    public async Task InvokeAsync(ShellPipelineContext context, MiddlewareDelegate<ShellPipelineContext> next, CancellationToken ct) {
        var policy = context.TimeoutPolicy;

        if (policy.AbsoluteTimeoutSeconds is not { } policySeconds || policySeconds <= 0) {
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        var configSeconds = _config.AbsoluteTimeoutSeconds;
        var baseSeconds = configSeconds > 0 ? configSeconds : policySeconds;

        // 尊重 OverrideTimeout（由 ShellTimeoutKeywordMiddleware 等设置）— 若大于基准上限则采用
        // 支持脚本内含 sleep/Start-Sleep 等等待关键字时自动延长超时，规避默认超时终止
        var effectiveSeconds = context.OverrideTimeout is { } overrideMs && overrideMs / 1000 > baseSeconds
            ? overrideMs / 1000
            : baseSeconds;

        var absoluteTimeout = TimeSpan.FromSeconds(effectiveSeconds);
        using var cts = TimeoutHelper.CreateLinkedTimeout(ct, absoluteTimeout);

        try {
            await next(context, cts.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
            _logger?.LogWarning("Shell 命令绝对超时 ({Seconds}s): {Command}", effectiveSeconds, context.Command);
            KillProcessByCommand(context.Command);
            SetTimeoutResult(context, effectiveSeconds);
        } catch (TimeoutException ex) when (!ct.IsCancellationRequested) {
            _logger?.LogWarning("Shell 命令超时: {Command} - {Message}", context.Command, ex.Message);
            KillProcessByCommand(context.Command);
            SetTimeoutResult(context, effectiveSeconds);
        }
    }

    private void KillProcessByCommand(string command) {
        if (_sessionToolMap is null) return;
        // ADR 0171: 按当前执行作用域限定，避免把另一个会话里的同名命令一起杀掉
        var scope = SubAgentContext.Current;
        var killed = _sessionToolMap.KillByCommand(command, scope?.SessionId, scope?.AgentId);
        if (killed > 0)
            _logger?.LogWarning("超时后通过 SessionToolMap 杀死进程: {Command} (killed={Killed})", command, killed);
    }

    private static void SetTimeoutResult(ShellPipelineContext context, int seconds) {
        var toolName = context.Provider.Kind == SystemActuatorKind.PowerShell ? ShellToolNameEnumConstants.Powershell : ShellToolNameEnumConstants.Bash;
        var sb = new StringBuilder(512);
        sb.AppendLine($"命令执行超时（{seconds}秒）。");
        sb.AppendLine();
        sb.AppendLine($"**命令**: `{context.Command}`");
        sb.AppendLine();
        sb.AppendLine($"如果需要继续执行此命令，请调用 `{SystemToolNameEnumConstants.ResumeTimedOutTask}` 工具：");
        sb.AppendLine($"- original_command: \"{context.Command}\"");
        sb.AppendLine($"- original_tool: \"{toolName}\"");
        sb.AppendLine("- timeout_minutes: 10 (默认10分钟续期)");

        var diagnostic = BuildTimeoutDiagnostic(sb.ToString(), context.Command, seconds, toolName);
        context.Result = ToolResultBuilder.Error().WithText(diagnostic.FormattedMessage).WithDiagnostic(diagnostic)
            .WithEntityMetadata(EntityMetadataEntry.Int("exit_code", -1))
            .WithEntityMetadata(EntityMetadataEntry.Bool("interrupted", true))
            .WithEntityMetadata(EntityMetadataEntry.Long("execution_time_ms", seconds * 1000L))
            .Build();
    }

    internal static ToolDiagnostic BuildTimeoutDiagnostic(string formattedMessage, string command, int seconds, string toolName) =>
        ToolDiagnostic.Create(
            reason: "命令执行超时",
            formattedMessage: formattedMessage,
            details:
            [
                new DiagnosticDetail("command", command),
                new DiagnosticDetail("timeout_seconds", seconds.ToString()),
                new DiagnosticDetail("tool", toolName)
            ],
            suggestions: [$"调用 {SystemToolNameEnumConstants.ResumeTimedOutTask} 工具续期执行"]);
}