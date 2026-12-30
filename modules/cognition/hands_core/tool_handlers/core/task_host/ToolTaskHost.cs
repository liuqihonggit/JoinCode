namespace Tools.Handlers;

/// <summary>
/// 工具任务宿主的进程内实现（ADR 0173 P5b）。
/// <para>只做四件事：登记任务、记录终态、接受取消、按会话收尾。
/// 本类不发唤醒：回灌时机由调用方（QueryEngine）决定 —— 前台已经等到结果的调用不该再回灌一次。</para>
/// <para>条目在终态后保留（<c>tool_task_output</c> 要能取历史结果），由 <see cref="CancelSession"/> 统一清理，
/// 因此不会随回合无限增长。</para>
/// </summary>
public sealed class ToolTaskHost : IToolTaskHost {
    private readonly ConcurrentDictionary<TaskId, ToolTaskEntry> _tasks = new();
    private readonly IClockService _clock;
    private readonly IActiveRuntimeClock? _runtimeClock;
    private readonly ILogger<ToolTaskHost>? _logger;
    private readonly IToolTaskRetryPolicy? _retryPolicy;
    private readonly IToolRetryLedger? _ledger;

    /// <summary>构造函数。</summary>
    /// <param name="clock">时钟服务 — 测试可控。</param>
    /// <param name="logger">日志；可空（独立宿主）。</param>
    /// <param name="runtimeClock">活跃运行时时钟（ADR 0177 — 展示活跃耗时并单列睡眠/挂起；可空则退回墙钟口径）。</param>
    /// <param name="retryPolicy">托管重试策略（DSG066）；可空 = 不重试（未装配时退回现状行为）。</param>
    /// <param name="ledger">重试失败台账（DSG066 P7）；可空 = 不给建议文本。</param>
    public ToolTaskHost(
        IClockService clock, ILogger<ToolTaskHost>? logger = null, IActiveRuntimeClock? runtimeClock = null,
        IToolTaskRetryPolicy? retryPolicy = null, IToolRetryLedger? ledger = null) {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _logger = logger;
        _runtimeClock = runtimeClock;
        _retryPolicy = retryPolicy;
        _ledger = ledger;
        if (retryPolicy is not null) {
            Diag.WriteLine($"[TOOL-RETRY] enabled={JccFeatureFlags.ToolTransientRetryEnabled} policy={retryPolicy.GetType().Name} maxAttempts={retryPolicy.MaxAttempts} ledger={ledger?.GetType().Name ?? "none"}");
        }
    }

    /// <inheritdoc />
    public ToolTaskHandle Start(ToolTaskStartOptions options, Func<CancellationToken, Task<ToolResult>> execute) {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(execute);
        return Launch(options, execute, attempt: 1, retriedFrom: null);
    }

    /// <inheritdoc />
    public ToolTaskHandle? TryRestart(TaskId taskId) {
        if (taskId.IsEmpty) return null;
        if (!_tasks.TryGetValue(taskId, out var entry)) return null;
        if (entry.Execute is null || entry.Status is not ToolTaskStatus.Running) return null;
        if (!entry.TryCancel(_clock.GetUtcNow())) return null;

        // 新条目必须用全新的生命周期状态机（旧实例已 Cancelled 终态）；进度汇点沿用同一实例，
        // 新条目构造时重新 Attach，使执行体闭包继续把进度写进新条目（ADR 0225）。
        var restartOptions = entry.Options with { Lifecycle = null };
        _logger?.LogWarning("[ToolTaskHost] 重启任务 {OldTaskId} -> 第 {Attempt} 次尝试 {Tool}",
            taskId, entry.Attempt + 1, entry.ToolName);
        return Launch(restartOptions, entry.Execute, entry.Attempt + 1, retriedFrom: taskId.Value);
    }

    private ToolTaskHandle Launch(
        ToolTaskStartOptions options, Func<CancellationToken, Task<ToolResult>> execute, int attempt, string? retriedFrom) {
        var taskId = TaskId.From("tooltask-" + Guid.NewGuid().ToString("N")[..12]);
        var retryMaxAttempts = _retryPolicy?.EffectiveMaxAttempts(options) ?? 1;
        var entry = new ToolTaskEntry(taskId, options, _clock.GetUtcNow(), _runtimeClock, attempt, retriedFrom, retryMaxAttempts) {
            Execute = execute,
        };
        _tasks[taskId] = entry;

        // 任务引用存进条目：既保证异常可观察，又不需要丢弃赋值（JCC 禁止 fire-and-forget 的裸调用）。
        // Task.Run 保证 Start 立即返回：工具实现即使在第一个 await 前做 CPU 工作，也不会卡住调用线程。
        entry.Completion = Task.Run(() => RunAsync(entry, execute));
        _logger?.LogDebug("[ToolTaskHost] 委托执行 {TaskId} {Tool} attempt={Attempt}", taskId, options.ToolName, attempt);
        return new ToolTaskHandle(taskId, entry.Completion);
    }

    /// <inheritdoc />
    public ToolTaskSnapshot? TryGet(TaskId taskId) {
        if (taskId.IsEmpty) return null;
        return _tasks.TryGetValue(taskId, out var entry) ? entry.ToSnapshot(_clock.GetUtcNow(), _runtimeClock) : null;
    }

    /// <inheritdoc />
    public Task<ToolResult>? TryGetCompletion(TaskId taskId) {
        if (taskId.IsEmpty) return null;
        return _tasks.TryGetValue(taskId, out var entry) ? entry.Completion : null;
    }

    /// <inheritdoc />
    public IReadOnlyList<ToolTaskSnapshot> List(SessionId? sessionId = null, AgentId? agentId = null) {
        var now = _clock.GetUtcNow();
        return _tasks.Values
            .Where(entry => sessionId is null || entry.SessionId == sessionId)
            .Where(entry => agentId is null || entry.OwnerAgentId == agentId)
            .OrderByDescending(entry => entry.StartedAt)
            .Select(entry => entry.ToSnapshot(now, _runtimeClock))
            .ToArray();
    }

    /// <inheritdoc />
    public bool TryFindRunningByWaitKey(SessionId? sessionId, string matchKey, [NotNullWhen(true)] out ToolTaskSnapshot? task) {
        if (!string.IsNullOrWhiteSpace(matchKey)) {
            var now = _clock.GetUtcNow();
            foreach (var entry in _tasks.Values) {
                if (entry.Status != ToolTaskStatus.Running) continue;
                if (!string.Equals(entry.WaitKey, matchKey, StringComparison.Ordinal)) continue;
                if (sessionId is not null && entry.SessionId != sessionId) continue;
                task = entry.ToSnapshot(now, _runtimeClock);
                return true;
            }
        }
        task = null;
        return false;
    }

    /// <inheritdoc />
    public bool TryCancel(TaskId taskId) {
        if (taskId.IsEmpty) return false;
        if (!_tasks.TryGetValue(taskId, out var entry)) return false;

        if (!entry.TryCancel(_clock.GetUtcNow())) return false;
        _logger?.LogInformation("[ToolTaskHost] 取消 {TaskId} {Tool}", taskId, entry.ToolName);
        return true;
    }

    /// <inheritdoc />
    public int CancelSession(SessionId sessionId) {
        if (sessionId.IsEmpty) return 0;

        var cancelled = 0;
        foreach (var pair in _tasks) {
            if (pair.Value.SessionId != sessionId) continue;
            // 会话收尾必须走 lifecycle 的取消迁移，保证快照/审计与执行体令牌看到同一个终态；
            // 只 Cancel 令牌会让忽略取消的执行体把条目留在 Running，状态机不再收敛。
            if (pair.Value.TryCancel(_clock.GetUtcNow()))
                cancelled++;
            _tasks.TryRemove(pair.Key, out _);
        }
        if (cancelled > 0)
            _logger?.LogInformation("[ToolTaskHost] 会话收尾取消 {Count} 个工具任务", cancelled);
        return cancelled;
    }

    /// <inheritdoc />
    public int CancelByAgent(AgentId agentId) {
        if (agentId.IsEmpty) return 0;

        var cancelled = 0;
        foreach (var pair in _tasks) {
            if (pair.Value.OwnerAgentId != agentId) continue;
            if (pair.Value.TryCancel(_clock.GetUtcNow()))
                cancelled++;
            _tasks.TryRemove(pair.Key, out _);
        }
        if (cancelled > 0)
            _logger?.LogInformation("[ToolTaskHost] Bot {AgentId} 释放取消 {Count} 个工具任务", agentId, cancelled);
        return cancelled;
    }

    /// <summary>
    /// 执行体包装 —— 异常不外泄，<see cref="ToolTaskHandle.Completion"/> 的等待方永远拿到结果对象。
    /// <para>终态以"先写者胜"：取消被接受后，执行体即使随后正常返回，也不会把状态改回 Completed。</para>
    /// <para>
    /// 托管重试（DSG066）：工具返回结构化瞬态错误（EF005 / EF006）且声明 <c>retry: transient</c> 时，
    /// 本循环在后台任务内按预算/退避重跑同一执行体 —— 任务保持 Running，<see cref="ToolTaskHandle.Completion"/> 在终态前不完成，
    /// 前台因此不会因中间失败被反复唤醒；取消（<c>tool_task_cancel</c> / 会话收尾）在退避等待中同样立即生效。
    /// </para>
    /// </summary>
    private enum RetryStep { Retried, Exhausted, Cancelled }

    private async Task<ToolResult> RunAsync(ToolTaskEntry entry, Func<CancellationToken, Task<ToolResult>> execute) {
        var token = entry.CancelSource.Token;
        var activeAnchorMs = _runtimeClock is null ? 0 : (long)_runtimeClock.Active.TotalMilliseconds;

        while (true) {
            ToolResult outcome;
            try {
                outcome = await execute(token).ConfigureAwait(false);
            } catch (OperationCanceledException) when (token.IsCancellationRequested) {
                var cancelled = BuildTerminalResult(entry.ToolName, "已取消", isError: true);
                entry.Cancel(cancelled, _clock.GetUtcNow());
                return cancelled;
            } catch (Exception ex) {
                return FinishFailed(entry,
                    BuildTerminalResult(entry.ToolName, $"工具调用失败: {ex.Message}", isError: true), ex.Message);
            }

            // 瞬态失败 → 托管重试（仅结构化瞬态错误码 + 显式声明 retry: transient 的工具）。
            var policy = _retryPolicy;
            if (outcome.IsError && policy is not null && policy.ShouldRetry(entry.Options, outcome)) {
                var (step, retryOutcome) = await HandleTransientFailureAsync(entry, outcome, activeAnchorMs, token, policy).ConfigureAwait(false);
                if (step == RetryStep.Cancelled) return retryOutcome;
                if (step == RetryStep.Retried) continue;
                outcome = retryOutcome;
            }

            entry.ClearNextRetry();
            if (!entry.Complete(outcome, _clock.GetUtcNow()))
                return BuildTerminalResult(entry.ToolName, "已取消", isError: true);
            if (outcome.IsError)
                _logger?.LogWarning("[ToolTaskHost] {TaskId} {Tool} 终态失败（重试上限 {MaxAttempts}）", entry.TaskId, entry.ToolName, entry.RetryMaxAttempts);
            else
                _ledger?.RecordSuccess(entry.WaitKey, entry.ToolName);
            if (entry.HasRetried && !outcome.IsError)
                BackgroundEventMetrics.RecordTransientRetrySucceeded();
            return outcome;
        }
    }

    /// <summary>
    /// 处理一次瞬态失败：预算未耗尽 → 记录重试信息并退避等待；耗尽 → 包装终态错误文案；等待中被取消 → 立即收尾。
    /// </summary>
    private async Task<(RetryStep Step, ToolResult Outcome)> HandleTransientFailureAsync(
        ToolTaskEntry entry, ToolResult outcome, long activeAnchorMs, CancellationToken token, IToolTaskRetryPolicy policy) {
        var lastError = ExtractRetryError(outcome);
        var activeElapsed = ActiveElapsedSince(entry.StartedAt, activeAnchorMs);
        if (policy.BudgetExhausted(entry.Options, entry.Attempt, activeElapsed)) {
            BackgroundEventMetrics.RecordTransientRetryExhausted();
            _ledger?.RecordRetryExhausted(entry.WaitKey, entry.ToolName, entry.Attempt, lastError);
            return (RetryStep.Exhausted, BuildRetryExhaustedResult(entry, outcome, lastError));
        }

        var delay = policy.NextDelay(entry.Attempt);
        var failedAttempt = entry.Attempt;
        _ledger?.RecordTransientFailure(entry.WaitKey, entry.ToolName, outcome.ErrorCode ?? "transient");
        entry.MarkRetry(lastError, _clock.GetUtcNow() + delay);
        entry.IncrementAttempt();
        BackgroundEventMetrics.RecordTransientRetry();
        _logger?.LogWarning(
            "[ToolTaskHost] {TaskId} {Tool} 第 {Attempt} 次尝试瞬态失败（{Error}），{DelayMs}ms 后重试（最多 {MaxAttempts} 次）",
            entry.TaskId, entry.ToolName, failedAttempt, lastError, (int)delay.TotalMilliseconds, entry.RetryMaxAttempts);
        Diag.WriteLine(
            $"[TOOL-RETRY] task={entry.TaskId} tool={entry.ToolName} attempt={failedAttempt} error={lastError} next={entry.Attempt} max={entry.RetryMaxAttempts} delayMs={(int)delay.TotalMilliseconds}");
        try {
            await Task.Delay(delay, token).ConfigureAwait(false);
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            var cancelled = BuildTerminalResult(entry.ToolName, "已取消", isError: true);
            if (entry.Status is not (ToolTaskStatus.Cancelled or ToolTaskStatus.Abandoned))
                entry.Cancel(cancelled, _clock.GetUtcNow());
            return (RetryStep.Cancelled, cancelled);
        }
        return (RetryStep.Retried, outcome);
    }

    private ToolResult FinishFailed(ToolTaskEntry entry, ToolResult failed, string errorMessage) {
        if (!entry.Fail(failed, errorMessage, _clock.GetUtcNow()))
            return BuildTerminalResult(entry.ToolName, "已取消", isError: true);
        _logger?.LogWarning("[ToolTaskHost] {TaskId} {Tool} 失败", entry.TaskId, entry.ToolName);
        return failed;
    }

    private TimeSpan ActiveElapsedSince(DateTimeOffset startedAt, long activeAnchorMs) =>
        _runtimeClock is null
            ? _clock.GetUtcNow() - startedAt
            : TimeSpan.FromMilliseconds((long)_runtimeClock.Active.TotalMilliseconds - activeAnchorMs);

    private static string ExtractRetryError(ToolResult outcome) {
        var message = outcome.Diagnostic?.FormattedMessage;
        if (string.IsNullOrWhiteSpace(message)) message = outcome.GetFirstText();
        if (string.IsNullOrWhiteSpace(message)) message = "未知错误";
        message = message.ReplaceLineEndings(" ").Trim();
        return message.Length <= 160 ? message : message[..160] + "…";
    }

    private ToolResult BuildRetryExhaustedResult(ToolTaskEntry entry, ToolResult lastResult, string lastError) {
        var attempts = entry.Attempt;
        var retried = Math.Max(0, attempts - 1);
        var prefix = $"工具 '{entry.ToolName}' 已尝试 {attempts} 次（自动重试 {retried} 次）仍失败：{lastError}\n"
            + "不要原样重发同一调用；先看最后错误判断原因，必要时换只读工具确认状态后再决定下一步。\n";
        var advice = _ledger?.TryGetAdvice(entry.WaitKey, entry.ToolName, out var found) == true ? found.Text : null;
        if (advice is not null)
            prefix += $"建议：{advice}\n";
        var content = new List<ToolContent> {
            new() { Type = ToolContentType.Text, Text = prefix + lastResult.GetFirstText() }
        };
        content.AddRange(lastResult.Content.Skip(1));
        return lastResult with { Content = content };
    }

    private static ToolResult BuildTerminalResult(string toolName, string text, bool isError) =>
        new() {
            IsError = isError,
            Content = [new() { Type = ToolContentType.Text, Text = $"工具 '{toolName}' {text}" }]
        };
}

/// <summary>
/// 单个任务的内部状态 — 终态字段用引用整体替换（不加锁，读方看到旧终态也不会误判"仍在跑"）。
/// </summary>
internal sealed class ToolTaskEntry {
    private readonly IActiveRuntimeClock? _runtimeClock;
    private readonly long _activeAnchorMs;
    private readonly long _suspendedAnchorMs;
    private readonly ToolCallLifecycle _lifecycle;
    private int _attempt;
    private long _lastProgressTicks;
    private string? _lastProgressMessage;
    private ToolProgressData? _lastProgress;
    private string? _lastRetryError;
    private long _nextRetryAtTicks;

    /// <summary>创建一个任务条目。</summary>
    /// <param name="taskId">句柄。</param>
    /// <param name="options">启动上下文。</param>
    /// <param name="startedAt">开始时间。</param>
    /// <param name="runtimeClock">活跃时钟（可空 — 空时退回墙钟口径）。</param>
    /// <param name="attempt">第几次尝试（首次=1）。</param>
    /// <param name="retriedFrom">由哪个任务句柄重启而来；首次为 null。</param>
    /// <param name="retryMaxAttempts">本次调用生效的最大尝试次数（含首次；1=不自动重试，DSG066 协议出参）。</param>
    public ToolTaskEntry(
        TaskId taskId, ToolTaskStartOptions options, DateTimeOffset startedAt,
        IActiveRuntimeClock? runtimeClock = null, int attempt = 1, string? retriedFrom = null, int retryMaxAttempts = 1) {
        TaskId = taskId;
        ToolName = options.ToolName;
        GroupId = options.GroupId;
        SessionId = options.SessionId;
        OwnerAgentId = options.OwnerAgentId;
        Bot = options.Bot;
        Subject = options.Subject;
        WaitKey = options.WaitKey;
        StartedAt = startedAt;
        Options = options;
        _attempt = attempt;
        RetryMaxAttempts = Math.Max(1, retryMaxAttempts);
        RetriedFrom = retriedFrom;
        _runtimeClock = runtimeClock;
        _activeAnchorMs = runtimeClock is null ? 0 : (long)runtimeClock.Active.TotalMilliseconds;
        _suspendedAnchorMs = runtimeClock is null ? 0 : (long)runtimeClock.Suspended.TotalMilliseconds;
        // 调用方（QueryEngine）通常已经 Admit 过：backend 直接 Offloaded，bounded 从 ForegroundWaiting 转过来。
        // 独立宿主/直调没有外部实例，这里补一个并直接进入 Offloaded —— 能进这个宿主的调用本来就是后台调用。
        _lifecycle = options.Lifecycle ?? new ToolCallLifecycle();
        if (_lifecycle.Phase == ToolCallPhase.Declared) {
            _lifecycle.Admit(ToolCallOperation.AdmitOffloaded);
        }
        options.ProgressSink?.Attach(ReportProgress);
    }

    /// <summary>原始启动上下文 — 重启时复用（生命周期实例会被替换为新建）。</summary>
    public ToolTaskStartOptions Options { get; }

    /// <summary>第几次尝试（首次=1；看门狗重启 / 托管瞬态重试后递增）。</summary>
    public int Attempt => Volatile.Read(ref _attempt);

    /// <summary>本次调用生效的最大尝试次数（含首次；1=不自动重试）。</summary>
    public int RetryMaxAttempts { get; }

    /// <summary>托管瞬态重试：进入下一次尝试前递增尝试序号（DSG066）。</summary>
    public void IncrementAttempt() => Interlocked.Increment(ref _attempt);

    /// <summary>托管瞬态重试：记录最近一次瞬态失败与下一次重试预计时刻（DSG066）。</summary>
    /// <param name="error">失败摘要。</param>
    /// <param name="nextRetryAt">下一次重试预计时刻。</param>
    public void MarkRetry(string error, DateTimeOffset nextRetryAt) {
        Volatile.Write(ref _lastRetryError, error);
        Interlocked.Exchange(ref _nextRetryAtTicks, nextRetryAt.UtcTicks);
        // 重试等待视为任务仍在推进：刷新进度心跳，看门狗不把退避等待误判为卡死。
        Interlocked.Exchange(ref _lastProgressTicks, DateTimeOffset.UtcNow.UtcTicks);
    }

    /// <summary>进入终态：清掉「下一次重试」标记（最近失败摘要保留供排查）。</summary>
    public void ClearNextRetry() => Interlocked.Exchange(ref _nextRetryAtTicks, 0);

    /// <summary>本条目是否经历过托管瞬态重试（区别于看门狗 TryRestart 产生的 Attempt 递增）。</summary>
    public bool HasRetried => Volatile.Read(ref _lastRetryError) is not null;

    /// <summary>由哪个任务句柄重启而来；首次为 null。</summary>
    public string? RetriedFrom { get; }

    /// <summary>执行体 — 供 <see cref="ToolTaskHost.TryRestart"/> 用同一闭包重启；未设置时不可重启。</summary>
    public Func<CancellationToken, Task<ToolResult>>? Execute { get; init; }

    /// <summary>接收工具进度 — 只记录时间与文本，不改变执行终态。</summary>
    private void ReportProgress(ToolProgressData progress) {
        Interlocked.Exchange(ref _lastProgressTicks, DateTimeOffset.UtcNow.UtcTicks);
        Volatile.Write(ref _lastProgressMessage, progress.Message);
        Volatile.Write(ref _lastProgress, progress);
    }

    /// <summary>句柄。</summary>
    public TaskId TaskId { get; }

    /// <summary>工具名。</summary>
    public string ToolName { get; }

    /// <summary>所属工具组。</summary>
    public string GroupId { get; }

    /// <summary>目标会话；null 表示无会话归属。</summary>
    public SessionId? SessionId { get; }

    /// <summary>派发任务的 Agent 标识（DSG069）；null 表示未知/独立宿主。</summary>
    public AgentId? OwnerAgentId { get; }

    /// <summary>派发任务的 bot 类型（DSG069）；null 表示未知。</summary>
    public string? Bot { get; }

    /// <summary>等待对象主题（DSG058）；null 表示未提取。</summary>
    public string? Subject { get; }

    /// <summary>等待对象键（DSG058）；null 表示不参与分组。</summary>
    public string? WaitKey { get; }

    /// <summary>开始时间。</summary>
    public DateTimeOffset StartedAt { get; }

    /// <summary>取消源 — 取消即触发执行体收到的令牌。</summary>
    public CancellationTokenSource CancelSource { get; } = new();

    /// <summary>完成信号；<see cref="ToolTaskHost.Start"/> 之后被赋值。</summary>
    public Task<ToolResult> Completion { get; set; } = Task.FromResult(new ToolResult());

    /// <summary>当前状态；终态写入后不再变化 —— 由 <see cref="ToolCallLifecycle"/> 投影（ADR 0220）。</summary>
    public ToolTaskStatus Status => _lifecycle.ToTaskStatus();

    /// <summary>记录正常完成；返回 false 表示终态已被取消抢先写入。</summary>
    /// <param name="result">工具结果。</param>
    /// <param name="finishedAt">结束时间。</param>
    public bool Complete(ToolResult result, DateTimeOffset finishedAt) {
        if (!_lifecycle.TryComplete(result, finishedAt, ActiveNowMs, SuspendedNowMs)) return false;
        ClearNextRetry();
        return true;
    }

    /// <summary>记录取消；返回 false 表示已是终态。</summary>
    /// <param name="result">取消时返回的结果对象。</param>
    /// <param name="finishedAt">结束时间。</param>
    public bool Cancel(ToolResult? result, DateTimeOffset finishedAt) {
        if (!_lifecycle.TryCancel(result, finishedAt, ActiveNowMs, SuspendedNowMs)) return false;
        ClearNextRetry();
        return true;
    }

    /// <summary>记录失败；返回 false 表示终态已被取消抢先写入。</summary>
    /// <param name="result">失败结果对象。</param>
    /// <param name="error">异常摘要。</param>
    /// <param name="finishedAt">结束时间。</param>
    public bool Fail(ToolResult result, string error, DateTimeOffset finishedAt) {
        if (!_lifecycle.TryFail(result, error, finishedAt, ActiveNowMs, SuspendedNowMs)) return false;
        ClearNextRetry();
        return true;
    }

    /// <summary>
    /// 接受取消：立即把状态写成 Cancelled 并触发执行体令牌。
    /// <para>取消是"先写者胜"的终态，因此 <c>tool_task_cancel</c> 返回成功之后，
    /// 任何后续 <c>tool_task_list</c>/<c>tool_task_output</c> 都不会再看到"仍在运行"。</para>
    /// </summary>
    /// <param name="finishedAt">取消被接受的时间。</param>
    public bool TryCancel(DateTimeOffset finishedAt) {
        if (!_lifecycle.TryCancel(null, finishedAt, ActiveNowMs, SuspendedNowMs))
            return false;
        ClearNextRetry();
        CancelSource.Cancel();
        return true;
    }

    /// <summary>当前活跃累计（毫秒）— 未接入活跃时钟时为零。</summary>
    private long ActiveNowMs => _runtimeClock is null ? 0 : (long)_runtimeClock.Active.TotalMilliseconds;

    /// <summary>当前挂起累计（毫秒）— 未接入活跃时钟时为零。</summary>
    private long SuspendedNowMs => _runtimeClock is null ? 0 : (long)_runtimeClock.Suspended.TotalMilliseconds;

    /// <summary>生成只读快照。</summary>
    /// <param name="now">当前时间（墙钟口径的兜底基准）。</param>
    /// <param name="runtimeClock">活跃时钟（可空 — 空时退回墙钟口径）。</param>
    public ToolTaskSnapshot ToSnapshot(DateTimeOffset now, IActiveRuntimeClock? runtimeClock = null) {
        var terminal = _lifecycle.Terminal;
        var clock = runtimeClock ?? _runtimeClock;
        TimeSpan elapsed;
        TimeSpan suspended;

        if (clock is null) {
            var finishedAt = terminal?.FinishedAt ?? now;
            elapsed = finishedAt - StartedAt;
            suspended = TimeSpan.Zero;
        } else {
            var activeMs = terminal?.ActiveAtFinishMs ?? (long)clock.Active.TotalMilliseconds;
            var suspendedMs = terminal?.SuspendedAtFinishMs ?? (long)clock.Suspended.TotalMilliseconds;
            elapsed = TimeSpan.FromMilliseconds(activeMs - _activeAnchorMs);
            suspended = TimeSpan.FromMilliseconds(suspendedMs - _suspendedAnchorMs);
        }

        if (elapsed < TimeSpan.Zero)
            elapsed = TimeSpan.Zero;
        if (suspended < TimeSpan.Zero)
            suspended = TimeSpan.Zero;

        return new ToolTaskSnapshot(
            TaskId,
            ToolName,
            GroupId,
            SessionId,
            StartedAt,
            _lifecycle.ToTaskStatus(),
            elapsed,
            terminal?.Result,
            terminal?.Error) {
            Suspended = suspended,
            Subject = Subject,
            WaitKey = WaitKey,
            OwnerAgentId = OwnerAgentId,
            Bot = Bot,
            LastProgressAt = Interlocked.Read(ref _lastProgressTicks) is var ticks && ticks > 0
                ? new DateTimeOffset(ticks, TimeSpan.Zero)
                : null,
            ProgressMessage = Volatile.Read(ref _lastProgressMessage),
            LastProgress = Volatile.Read(ref _lastProgress),
            Attempt = Attempt,
            RetryMaxAttempts = RetryMaxAttempts,
            LastRetryError = Volatile.Read(ref _lastRetryError),
            NextRetryAt = Interlocked.Read(ref _nextRetryAtTicks) is var retryTicks && retryTicks > 0
                ? new DateTimeOffset(retryTicks, TimeSpan.Zero)
                : null,
        };
    }
}
