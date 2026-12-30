namespace Tools.Shell;

/// <summary>
/// 绝对超时中间件 — 读取 ShellPipelineContext.TimeoutPolicy 强制截断超时上限
/// 替代 FixedTimeoutMiddleware(120s) 硬编码，由类继承体系（OneShotCommandGroup/LongRunningGroup）驱动
/// 位置：管道最前端，在 Validation 之前
///
/// ADR 0172 语义：**到期不执刑，只交权**。到达上限时不取消、不杀进程，而是把命令转后台
/// （生成后台任务 ID、前台立刻拿到句柄），由主代理决定"继续等 / 追加预算 / 停止"。
/// 只有无法交权（上下文缺失或已非运行态）时才退回旧的"中断 + 杀进程 + 超时结果"。
/// 理由：编译这类任务一旦被杀就等于重置全部进度，重跑不仅浪费，上下文压缩后还会忘记历史时长，
/// 形成"3 分钟杀一次、再 4 分钟重跑"的循环。
/// 配置: ShellExecutionConfig.AbsoluteTimeoutSeconds 覆盖默认120s，0=禁用
/// </summary>
public sealed partial class AbsoluteTimeoutMiddleware : ServiceEntity, IShellMiddleware {
    private readonly ShellExecutionConfig _config;
    private readonly SessionToolMap? _sessionToolMap;
    private readonly ILogger<AbsoluteTimeoutMiddleware>? _logger;

    /// <summary>
    /// 构造绝对超时中间件
    /// </summary>
    /// <param name="config">Shell 执行配置</param>
    /// <param name="sessionToolMap">session 级别工具生命周期 map（可选，注入后无法交权时杀进程，ADR 0153 统一超时）</param>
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

        if (policy.AbsoluteTimeout is not { } policyTimeout || policyTimeout.IsZero) {
            await next(context, ct).ConfigureAwait(false);
            return;
        }

        // 配置 DTO ShellExecutionConfig 仍保留秒数 int；基准时长取配置，配置为 0 时回落策略时长
        var configSeconds = _config.AbsoluteTimeoutSeconds;
        var baseSeconds = configSeconds > 0 ? configSeconds : (int)policyTimeout.TotalSeconds;

        // 尊重 OverrideTimeout（由 ShellTimeoutKeywordMiddleware 等设置）— 若大于基准上限则采用
        // 支持脚本内含 sleep/Start-Sleep 等等待关键字时自动延长超时，规避默认超时终止
        var effectiveSeconds = context.OverrideTimeout is { } overrideMs && overrideMs / 1000 > baseSeconds
            ? overrideMs / 1000
            : baseSeconds;

        var absoluteTimeout = TimeSpan.FromSeconds(effectiveSeconds);

        // 只有"交权失败"时才用这个令牌强制中断执行，正常路径下不取消 → 进程不会被杀
        using var forceCts = new CancellationTokenSource();
        using var execCts = CancellationTokenSource.CreateLinkedTokenSource(ct, forceCts.Token);

        var exec = next(context, execCts.Token);

        try {
            // ADR 0177: 绝对预算按"活跃时长"消耗 —— 分片等待，睡眠/挂起期间不推进预算。
            // 否则合盖 3h 唤醒会让 Task.Delay 立刻到期，把一条还在正常跑的命令当成超时。
            var completed = await WaitForActiveBudgetAsync(exec, absoluteTimeout, ct).ConfigureAwait(false);

            if (!completed) {
                // 全前台（ADR 0253）：到期不交权 —— 回退「中断 + 杀进程 + 超时结果」，不返回后台句柄。
                if (!JccExecutionMode.ForegroundTools && TryDetach(context)) {
                    _logger?.LogInformation("命令到达上限转后台（不杀进程，交主代理决策）: {Seconds}s, {Command}", effectiveSeconds, context.Command);
                } else {
                    _logger?.LogWarning("命令到达上限且不交权（全前台或无法交权），回退中断: {Seconds}s, {Command}", effectiveSeconds, context.Command);
                    forceCts.Cancel();
                }
            }

            await exec.ConfigureAwait(false);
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

    /// <summary>
    /// 按活跃时长等待执行完成 — 睡眠/休眠/挂起期间不消耗绝对预算（ADR 0177）
    /// <para>每片最长 30s；片间用 <see cref="ActiveRuntimeClock"/> 只累计真正被调度的时长。</para>
    /// </summary>
    /// <param name="exec">命令执行任务</param>
    /// <param name="budget">绝对预算</param>
    /// <param name="ct">外部取消令牌</param>
    /// <returns>预算耗尽前完成返回 true；预算耗尽仍未完成返回 false</returns>
    private static async Task<bool> WaitForActiveBudgetAsync(Task exec, TimeSpan budget, CancellationToken ct) {
        var clock = new ActiveRuntimeClock();
        var remaining = budget;
        var maxSlice = FeatureFlagCatalog.GetTimeSpan("AbsoluteTimeoutMiddleware.MaxSliceMs");

        while (remaining > TimeSpan.Zero) {
            if (ct.IsCancellationRequested)
                return true; // 交给 await exec 抛取消，不在这里抢先交权

            var slice = remaining < maxSlice ? remaining : maxSlice;
            var delay = Task.Delay(slice, ct);
            var winner = await Task.WhenAny(exec, delay).ConfigureAwait(false);
            if (winner == exec)
                return true;

            var before = clock.Active;
            clock.Advance(slice);
            remaining -= clock.Active - before;
        }

        return exec.IsCompleted;
    }

    /// <summary>
    /// 交权 — 把仍在运行的命令转后台，让前台立刻拿到句柄
    /// </summary>
    /// <param name="context">管道上下文（持有正在执行的命令上下文）</param>
    /// <returns>交权成功返回 true；上下文缺失或命令已非运行态返回 false</returns>
    private static bool TryDetach(ShellPipelineContext context) {
        // 目前只有 SystemActuatorCommandContext 具备"进程继续跑 + 前台交句柄"的能力
        return context.ExecutingContext is SystemActuatorCommandContext commandContext && commandContext.Detach(byUser: false);
    }

    private void KillProcessByCommand(string command) {
        if (_sessionToolMap is null) return;
        // ADR 0171: 按当前执行作用域限定，避免把另一个会话里的同名命令一起杀掉
        var scope = SubAgentContext.Current;
        var killed = _sessionToolMap.KillByCommand(CommandLine.From(command), scope?.SessionId, scope?.AgentId);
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