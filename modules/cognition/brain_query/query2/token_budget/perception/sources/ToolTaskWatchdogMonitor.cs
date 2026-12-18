namespace Core.Query.Perception;

/// <summary>看门狗监控运行参数（ADR 0227）— 阈值、扫描间隔、自动恢复尝试次数与时钟注入口。</summary>
/// <param name="SuspectAfter">活跃时长怀疑阈值。</param>
/// <param name="EscalateAfter">活跃时长升级阈值。</param>
/// <param name="ScanInterval">后台常驻扫描周期间隔。</param>
/// <param name="RecoveryMaxAttempts">只读任务自动恢复最大尝试次数（含首次）。</param>
/// <param name="EnableAutoRecovery">是否允许监控自行创建恢复执行器（显式传入 recovery 时以传入者为准）。</param>
/// <param name="Now">当前时间提供器（测试可注假时钟；null=UtcNow）。</param>
public sealed record ToolTaskWatchdogOptions(
    TimeSpan SuspectAfter,
    TimeSpan EscalateAfter,
    TimeSpan ScanInterval,
    int RecoveryMaxAttempts = 2,
    bool EnableAutoRecovery = false,
    Func<DateTimeOffset>? Now = null) {
    /// <summary>从配置目录读取默认看门狗参数。</summary>
    /// <returns>默认参数。</returns>
    public static ToolTaskWatchdogOptions FromFeatureFlags() => new(
        FeatureFlagCatalog.GetTimeSpan("PerceptionSession.WatchdogSuspectMs"),
        FeatureFlagCatalog.GetTimeSpan("PerceptionSession.WatchdogEscalateMs"),
        FeatureFlagCatalog.GetTimeSpan("PerceptionSession.WatchdogMonitorIntervalMs"),
        FeatureFlagCatalog.GetInt("PerceptionSession.WatchdogRecoveryMaxAttempts"),
        JccFeatureFlags.ToolWatchdogAutoRecoveryEnabled);
}

/// <summary>
/// 会话级常驻看门狗监控（ADR 0227）— 宿主级单例，跨查询持有健康态、升级票据与恢复备注，
/// 由后台循环定时扫描并主动唤醒空闲会话；同时实现工具面需要的查询/确认契约。
/// <para>状态迁移全部走 CAS：首次 Suspect/Escalated 才触发唤醒/开票/入队/恢复，重复扫描与并发步首投影不会重复播报。</para>
/// </summary>
public sealed class ToolTaskWatchdogMonitor : IToolTaskWatchdogMonitor {
    private readonly IToolTaskHost _host;
    private readonly ToolTaskWatchdogOptions _options;
    private readonly ToolTaskWatchdogPolicyChain _policies;
    private readonly IAgentWaker? _waker;
    private readonly ISystemActuatorRegistry? _systemActuator;
    private readonly IAgentNotificationQueue? _mailbox;
    private readonly ILockWaitProbe? _lockProbe;
    private readonly INetworkReconnectProbe? _networkProbe;
    private readonly ToolTaskRecoveryExecutor? _recovery;
    private readonly Func<DateTimeOffset> _now;
    private readonly ConcurrentDictionary<string, ToolTaskHealthStateMachine> _states = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, EscalationInfo> _escalations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _recommendations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string?> _taskSessions = new(StringComparer.Ordinal);
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private int _started;

    /// <summary>创建看门狗监控。</summary>
    /// <param name="host">工具任务宿主。</param>
    /// <param name="options">看门狗参数；null 表示从 FeatureFlagCatalog 读取默认值。</param>
    /// <param name="waker">后台事件唤醒器（可选；用于空闲会话主动汇报）。</param>
    /// <param name="systemActuator">系统执行器任务表（可选；shell 任务状态证据）。</param>
    /// <param name="mailbox">代理通知队列（可选；邮箱深度证据与升级通知入队）。</param>
    /// <param name="lockProbe">锁等待探针（可选；未装配时证据写 <c>lock=unknown</c>）。</param>
    /// <param name="networkProbe">网络重连探针（可选；未装配时证据写 <c>network=unknown</c>）。</param>
    /// <param name="recovery">只读任务自动恢复执行器（可选；null 且启用自动恢复时由监控自建）。</param>
    public ToolTaskWatchdogMonitor(
        IToolTaskHost host,
        ToolTaskWatchdogOptions? options = null,
        IAgentWaker? waker = null,
        ISystemActuatorRegistry? systemActuator = null,
        IAgentNotificationQueue? mailbox = null,
        ILockWaitProbe? lockProbe = null,
        INetworkReconnectProbe? networkProbe = null,
        ToolTaskRecoveryExecutor? recovery = null) {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _options = options ?? ToolTaskWatchdogOptions.FromFeatureFlags();
        _policies = new ToolTaskWatchdogPolicyChain(_options.SuspectAfter, _options.EscalateAfter);
        _waker = waker;
        _systemActuator = systemActuator;
        _mailbox = mailbox;
        _lockProbe = lockProbe;
        _networkProbe = networkProbe;
        _now = _options.Now ?? (static () => DateTimeOffset.UtcNow);
        _recovery = recovery ?? (_options.EnableAutoRecovery
            ? new ToolTaskRecoveryExecutor(_host, _options.RecoveryMaxAttempts, ScheduleRestartedCompletionWake)
            : null);
    }

    /// <summary>扫描间隔（已兜底为正数）。</summary>
    private TimeSpan ScanInterval =>
        _options.ScanInterval > TimeSpan.Zero
            ? _options.ScanInterval
            : FeatureFlagCatalog.GetTimeSpan("PerceptionSession.WatchdogMonitorIntervalMs");

    /// <summary>启动后台常驻扫描循环（幂等）；宿主未启动 IHost 时由 EngineSessionFactory 显式调用。</summary>
    public void Start() {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return;
        var cts = new CancellationTokenSource();
        _loopCts = cts;
        _loopTask = RunLoopAsync(cts.Token);
        Diag.WriteLine($"[WATCHDOG] monitor loop started interval={ScanInterval.TotalMilliseconds:F0}ms");
    }

    /// <summary>停止后台常驻扫描循环（幂等，等待循环收尾）；不负责取消业务任务。</summary>
    /// <returns>停止完成。</returns>
    public async Task StopAsync() {
        var cts = Interlocked.Exchange(ref _loopCts, null);
        if (cts is null)
            return;
        cts.Cancel();
        var loop = _loopTask;
        _loopTask = null;
        if (loop is not null) {
            try {
                await loop.ConfigureAwait(false);
            } catch (OperationCanceledException) {
                // 主动停止是正常收尾路径。
            }
        }
        cts.Dispose();
        Diag.WriteLine("[WATCHDOG] monitor loop stopped");
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken) {
        while (!cancellationToken.IsCancellationRequested) {
            try {
                await ScanEventsAsync(cancellationToken).ConfigureAwait(false);
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                break;
            } catch (Exception ex) {
                Diag.WriteLine($"[WATCHDOG] monitor scan failed: {ex.Message}");
            }
            try {
                await Task.Delay(ScanInterval, cancellationToken).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                break;
            }
        }
    }

    /// <summary>
    /// 扫描所有任务并返回当前需要投影的感知事件（供步首感知源消费；监控循环调用时只取其中的状态迁移副作用）。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>看门狗感知事件列表。</returns>
    public async Task<IReadOnlyList<PerceptionEvent>> ScanEventsAsync(CancellationToken cancellationToken = default) {
        var events = new List<PerceptionEvent>();
        foreach (var snapshot in _host.List()) {
            _taskSessions[snapshot.TaskId] = snapshot.SessionId;
            if (snapshot.Status != ToolTaskStatus.Running) {
                CloseTerminal(snapshot);
                continue;
            }

            var decision = _policies.Evaluate(snapshot);
            var machine = _states.GetOrAdd(snapshot.TaskId, static _ => new ToolTaskHealthStateMachine());
            var firstSuspect = decision is not ToolTaskWatchdogDecision.Healthy
                && machine.TryTransit(ToolTaskHealthOperation.MarkSuspect);
            if (decision is not ToolTaskWatchdogDecision.Healthy) {
                machine.TryTransit(ToolTaskHealthOperation.Diagnose);
            }
            var escalatedNow = decision is ToolTaskWatchdogDecision.Escalate
                && machine.TryTransit(ToolTaskHealthOperation.Escalate);
            if (decision is ToolTaskWatchdogDecision.Healthy)
                continue;

            var notes = escalatedNow
                ? RaiseEscalation(snapshot)
                : CurrentNotes(snapshot, machine.Phase);
            _recommendations[snapshot.TaskId] = notes.Action.ToString();
            var text = await BuildTextAsync(snapshot, machine.Phase, notes, cancellationToken).ConfigureAwait(false);
            var escalated = machine.Phase is ToolTaskHealthState.Escalated;
            // 升级态使用独立事件键：否则 Suspect 的 Advisory 渲染记账会按 ReNotify 间隔压掉首次升级必达提示。
            var eventKey = escalated ? $"watchdog-escalated:{snapshot.TaskId}" : $"watchdog:{snapshot.TaskId}";
            events.Add(new PerceptionEvent {
                EventId = eventKey,
                Marker = eventKey,
                Kind = PerceptionSourceKind.Background,
                Severity = escalated
                    ? PerceptionEventSeverity.MustNotify
                    : PerceptionEventSeverity.Advisory,
                Text = text,
            });

            if (escalatedNow) {
                await DeliverEscalatedAsync(snapshot, text, notes, cancellationToken).ConfigureAwait(false);
            } else if (firstSuspect) {
                await DeliverSuspectAsync(snapshot, text, cancellationToken).ConfigureAwait(false);
            }
        }

        return events;
    }

    /// <inheritdoc />
    public ToolTaskWatchdogStatus? TryGetStatus(string taskId) {
        if (string.IsNullOrWhiteSpace(taskId))
            return null;
        _states.TryGetValue(taskId, out var health);
        _escalations.TryGetValue(taskId, out var escalation);
        if (health is null && escalation is null)
            return null;
        var healthState = health?.Phase ?? ToolTaskHealthState.Running;
        var ticket = escalation is null ? null : BuildTicket(taskId, escalation);
        var action = _recommendations.TryGetValue(taskId, out var rec) ? rec : ToolTaskRecoveryAction.Inspect.ToString();
        return new ToolTaskWatchdogStatus(taskId, healthState, action, ticket, escalation?.RecoveryNote);
    }

    /// <inheritdoc />
    public IReadOnlyList<ToolTaskWatchdogStatus> ListStatuses(string? sessionId = null) {
        var statuses = new List<ToolTaskWatchdogStatus>();
        foreach (var snapshot in _host.List(sessionId)) {
            if (TryGetStatus(snapshot.TaskId) is { } status)
                statuses.Add(status);
        }
        return statuses;
    }

    /// <summary>查询某任务的升级票据（诊断/工具面）；未升级或已关单返回 null。</summary>
    /// <param name="taskId">任务句柄。</param>
    public ToolTaskEscalationTicket? TryGetTicket(string taskId) {
        if (string.IsNullOrWhiteSpace(taskId) || !_escalations.TryGetValue(taskId, out var escalation))
            return null;
        return BuildTicket(taskId, escalation);
    }

    /// <summary>显式确认升级票据（AI/用户选定处置动作后调用）；票据不存在或已确认返回 false。</summary>
    /// <param name="taskId">任务句柄。</param>
    /// <param name="action">确认的处置动作（如 <c>cancel</c> / <c>wait</c> / <c>retry</c>）。</param>
    public bool TryConfirmTicket(string taskId, string action) {
        if (string.IsNullOrWhiteSpace(taskId) || string.IsNullOrWhiteSpace(action))
            return false;
        if (!_escalations.TryGetValue(taskId, out var escalation) || !escalation.Machine.TryConfirm(action))
            return false;

        Diag.WriteLine($"[WATCHDOG] escalation confirmed task={taskId} action={action}");
        return true;
    }

    /// <summary>清空指定会话的监控状态（会话翻页/结束清理时调用；不负责取消宿主任务）。</summary>
    /// <param name="sessionId">会话 id。</param>
    public void ClearSession(string sessionId) {
        if (string.IsNullOrWhiteSpace(sessionId))
            return;
        foreach (var pair in _taskSessions) {
            if (!string.Equals(pair.Value, sessionId, StringComparison.Ordinal))
                continue;
            RemoveTaskState(pair.Key);
        }
    }

    /// <summary>清空全部监控状态（宿主收尾兜底）。</summary>
    public void ClearAll() {
        _states.Clear();
        _escalations.Clear();
        _recommendations.Clear();
        _taskSessions.Clear();
    }

    private static ToolTaskEscalationTicket BuildTicket(string taskId, EscalationInfo escalation) =>
        new(TicketId(taskId), taskId, escalation.Machine.Phase, escalation.Machine.ConfirmedAction, escalation.RaisedAt);

    /// <summary>首次升级：开票据，并按幂等分类决定是否执行受限自动恢复。</summary>
    private EscalationNotes RaiseEscalation(ToolTaskSnapshot snapshot) {
        var escalation = _escalations.GetOrAdd(snapshot.TaskId, _ => new EscalationInfo(_now()));
        escalation.Machine.TryTransit(ToolTaskEscalationOperation.Raise);
        var action = ToolTaskRecoveryAdvisor.Recommend(snapshot, ToolTaskHealthState.Escalated);
        var recoveryNote = TryAutoRecover(snapshot, action);
        if (recoveryNote is not null)
            escalation.RecoveryNote = recoveryNote;
        Diag.WriteLine($"[WATCHDOG] escalated task={snapshot.TaskId} ticket={TicketId(snapshot.TaskId)} " +
                       $"action={action} elapsed={Format(snapshot.Elapsed)} recovery={recoveryNote ?? "-"}");
        return new EscalationNotes(TicketId(snapshot.TaskId), escalation.Machine.Phase, escalation.Machine.ConfirmedAction, action, recoveryNote);
    }

    private string? TryAutoRecover(ToolTaskSnapshot snapshot, ToolTaskRecoveryAction action) {
        if (_recovery is null || action is not ToolTaskRecoveryAction.Retry)
            return null;
        if (_recovery.TryRecover(snapshot) is { } restarted) {
            Diag.WriteLine($"[WATCHDOG] auto-recovery restarted task={snapshot.TaskId} -> {restarted.TaskId} attempt={snapshot.Attempt + 1}");
            return $"auto-recovery=restarted {restarted.TaskId} attempt={snapshot.Attempt + 1}";
        }
        return "auto-recovery=skipped";
    }

    private EscalationNotes CurrentNotes(ToolTaskSnapshot snapshot, ToolTaskHealthState state) {
        var action = ToolTaskRecoveryAdvisor.Recommend(snapshot, state);
        if (_escalations.TryGetValue(snapshot.TaskId, out var escalation))
            return new EscalationNotes(TicketId(snapshot.TaskId), escalation.Machine.Phase, escalation.Machine.ConfirmedAction,
                action, escalation.RecoveryNote);
        return new EscalationNotes(null, ToolTaskEscalationState.None, null, action, null);
    }

    /// <summary>任务终态：把已开票据按终态确认并关单（取消/完成/失败都是可观察的确认结果），并清掉监控状态。</summary>
    private void CloseTerminal(ToolTaskSnapshot snapshot) {
        _states.TryRemove(snapshot.TaskId, out _);
        _recommendations.TryRemove(snapshot.TaskId, out _);
        _taskSessions.TryRemove(snapshot.TaskId, out _);
        if (!_escalations.TryRemove(snapshot.TaskId, out var escalation))
            return;

        var confirmed = snapshot.Status switch {
            ToolTaskStatus.Cancelled => "cancel",
            ToolTaskStatus.Completed => "completed",
            ToolTaskStatus.Failed => "failed",
            _ => "closed",
        };
        escalation.Machine.TryConfirm(confirmed);
        escalation.Machine.TryTransit(ToolTaskEscalationOperation.Close);
        Diag.WriteLine($"[WATCHDOG] escalation closed task={snapshot.TaskId} status={snapshot.Status} confirmed={escalation.Machine.ConfirmedAction ?? "-"} state={escalation.Machine.Phase}");
    }

    private void RemoveTaskState(string taskId) {
        _states.TryRemove(taskId, out _);
        _escalations.TryRemove(taskId, out _);
        _recommendations.TryRemove(taskId, out _);
        _taskSessions.TryRemove(taskId, out _);
    }

    private async Task DeliverSuspectAsync(ToolTaskSnapshot snapshot, string text, CancellationToken cancellationToken) {
        Diag.WriteLine($"[WATCHDOG] suspect task={snapshot.TaskId} elapsed={Format(snapshot.Elapsed)}");
        if (_waker is null) {
            Diag.WriteLine($"[WATCHDOG] wake suspect skipped task={snapshot.TaskId} reason=waker-missing");
            return;
        }
        if (string.IsNullOrWhiteSpace(snapshot.SessionId)) {
            Diag.WriteLine($"[WATCHDOG] wake suspect skipped task={snapshot.TaskId} reason=no-session");
            return;
        }
        var outcome = await WakeAsync(snapshot.SessionId, WakeReason.ToolWarning, text, cancellationToken).ConfigureAwait(false);
        Diag.WriteLine($"[WATCHDOG] wake suspect task={snapshot.TaskId} session={snapshot.SessionId} outcome={outcome}");
        if (outcome is WakeOutcome.StartedTurn or WakeOutcome.RunningNoop)
            return;
        if (!JccFeatureFlags.PerceptionEnabled && _mailbox is not null) {
            _mailbox.EnqueueNotice(
                SubAgentContext.Current?.AgentId,
                $"<watchdog task_id=\"{snapshot.TaskId}\" action=\"inspect\">{System.Security.SecurityElement.Escape(text)}</watchdog>",
                $"watchdog:{snapshot.TaskId}",
                NoticeKind.Warning,
                snapshot.TaskId);
        }
    }

    private async Task DeliverEscalatedAsync(
        ToolTaskSnapshot snapshot, string text, EscalationNotes notes, CancellationToken cancellationToken) {
        if (_waker is null) {
            Diag.WriteLine($"[WATCHDOG] wake escalated skipped task={snapshot.TaskId} reason=waker-missing");
        } else if (string.IsNullOrWhiteSpace(snapshot.SessionId)) {
            Diag.WriteLine($"[WATCHDOG] wake escalated skipped task={snapshot.TaskId} reason=no-session");
        } else {
            var outcome = await WakeAsync(snapshot.SessionId, WakeReason.ToolHardLimit, text, cancellationToken).ConfigureAwait(false);
            Diag.WriteLine($"[WATCHDOG] wake escalated task={snapshot.TaskId} session={snapshot.SessionId} outcome={outcome}");
            if (outcome is WakeOutcome.StartedTurn)
                return;
        }
        EnqueueEscalationNotice(snapshot, text, notes);
    }

    private async Task<WakeOutcome> WakeAsync(
        string sessionId, WakeReason reason, string text, CancellationToken cancellationToken) {
        var waker = _waker;
        if (waker is null)
            return WakeOutcome.NoTarget;
        try {
            return await waker.WakeAsync(sessionId, reason, text, cancellationToken).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[WATCHDOG] wake failed session={sessionId} reason={reason}: {ex.Message}");
            return WakeOutcome.Rejected;
        }
    }

    private void ScheduleRestartedCompletionWake(ToolTaskHandle handle, string toolName, string? sessionId) {
        if (string.IsNullOrWhiteSpace(sessionId) || _waker is null)
            return;
        _ = ObserveRestartedCompletionAsync(handle, toolName, sessionId);
    }

    private async Task ObserveRestartedCompletionAsync(ToolTaskHandle handle, string toolName, string sessionId) {
        var waker = _waker;
        if (waker is null)
            return;
        try {
            var result = await handle.Completion.ConfigureAwait(false);
            var snapshot = _host.TryGet(handle.TaskId);
            if (snapshot?.Status is ToolTaskStatus.Cancelled or ToolTaskStatus.Abandoned)
                return;
            var text = BackgroundEventTexts.ToolTaskCompleted(
                toolName, handle.TaskId, snapshot?.Elapsed ?? TimeSpan.Zero, result.GetTextContent(), result.IsError,
                SubAgentContext.Current?.AgentId, snapshot?.Subject);
            var outcome = await waker.WakeAsync(sessionId, WakeReason.BackgroundTaskCompleted, text, CancellationToken.None)
                .ConfigureAwait(false);
            if (outcome is WakeOutcome.StartedTurn)
                return;
            _mailbox?.EnqueueNotice(
                SubAgentContext.Current?.AgentId, text, $"task:{handle.TaskId}", NoticeKind.Fact, handle.TaskId);
        } catch (Exception ex) {
            Diag.WriteLine($"[WATCHDOG] restarted completion wake failed task={handle.TaskId}: {ex.Message}");
        }
    }

    private static string TicketId(string taskId) => $"escalation:{taskId}";

    private async Task<string> BuildTextAsync(
        ToolTaskSnapshot snapshot, ToolTaskHealthState state, EscalationNotes notes, CancellationToken cancellationToken) {
        var suspended = snapshot.Suspended > TimeSpan.Zero
            ? $"，其中睡眠/挂起 {Format(snapshot.Suspended)} 已剔除"
            : string.Empty;
        var action = state is ToolTaskHealthState.Escalated
            ? "建议立即检查进程/锁/邮箱/网络证据；确认死锁或进程异常后 tool_task_cancel，或改用其他工具；不要静默重试写入。"
            : "先用 tool_task_wait/output 看进度；若长时间无进展，检查进程/锁/通信是否异常。";
        var evidence = await CollectEvidenceAsync(snapshot, cancellationToken).ConfigureAwait(false);
        var ticket = notes.TicketId is null
            ? string.Empty
            : $"，升级票据 {notes.TicketId} 状态 {notes.TicketState}" +
              (notes.ConfirmedAction is null ? string.Empty : $"（已确认 {notes.ConfirmedAction}）");
        var recovery = notes.RecoveryNote is null ? string.Empty : $"，{notes.RecoveryNote}";
        var policy = state is ToolTaskHealthState.Escalated
            ? "写入/未知类仅建议，不自动执行"
            : "仅建议，不自动执行";
        return $"后台任务 {snapshot.TaskId}（{snapshot.ToolName}）已运行 {Format(snapshot.Elapsed)}{suspended}，" +
               $"健康态 {state}。{evidence}。恢复建议={notes.Action}（{policy}）{ticket}{recovery}。{action}";
    }

    private void EnqueueEscalationNotice(ToolTaskSnapshot snapshot, string text, EscalationNotes notes) {
        if (_mailbox is null)
            return;
        var ticketId = notes.TicketId ?? TicketId(snapshot.TaskId);
        _mailbox.EnqueueNotice(
            SubAgentContext.Current?.AgentId,
            $"<watchdog task_id=\"{snapshot.TaskId}\" ticket=\"{ticketId}\" action=\"{notes.Action}\" " +
            $"allowed=\"cancel,wait,retry,switch_tool\">{System.Security.SecurityElement.Escape(text)}</watchdog>",
            $"watchdog:{snapshot.TaskId}",
            NoticeKind.HardLimit,
            snapshot.TaskId);
    }

    private async Task<string> CollectEvidenceAsync(ToolTaskSnapshot snapshot, CancellationToken cancellationToken) {
        var parts = new List<string>();
        if (snapshot.LastProgress is { } progress)
            parts.Add($"progress={progress.ProgressType} {Truncate(progress.Message, 120)}");

        if (snapshot.LastProgress is { Extra: var extra }
            && extra.TryGetValue("taskId", out var taskIdElement)
            && taskIdElement.GetString() is { Length: > 0 } shellTaskId
            && _systemActuator is not null) {
            var task = await _systemActuator.GetTaskAsync(shellTaskId, cancellationToken).ConfigureAwait(false);
            if (task is not null) {
                parts.Add($"shell={task.Status} active={Format(task.ActiveElapsed)} exit={task.ExitCode} " +
                          $"stderr={Truncate(task.Stderr, 80)}");
            }
        }

        if (snapshot.LastProgress is { Extra: var mcpExtra }
            && mcpExtra.TryGetValue("serverName", out var server)
            && server.GetString() is { Length: > 0 } serverName) {
            var status = mcpExtra.TryGetValue("status", out var statusElement) ? statusElement.GetString() : null;
            parts.Add($"mcp={serverName} status={status}");
        }

        parts.Add(DescribeMailbox());
        parts.Add(DescribeLock());
        parts.Add(DescribeNetwork());
        return "证据: " + string.Join("; ", parts);
    }

    private string DescribeMailbox() {
        if (_mailbox is null)
            return "agent-mailbox=unknown";
        return _mailbox.HasPendingNotifications
            ? $"agent-mailbox=pending depth={_mailbox.PendingCount}"
            : "agent-mailbox=empty depth=0";
    }

    private string DescribeLock() {
        if (_lockProbe?.TryGetSnapshot() is not { } lockEvidence)
            return "lock=unknown";
        if (lockEvidence.TotalWaits == 0 && lockEvidence.ActiveWaiters == 0)
            return "lock=idle waits=0";
        return $"lock=waits:{lockEvidence.TotalWaits} timeouts:{lockEvidence.TimeoutCount} " +
               $"active:{lockEvidence.ActiveWaiters} max:{Format(lockEvidence.MaxWait)}";
    }

    private string DescribeNetwork() {
        if (_networkProbe?.TryGetSnapshot() is not { } network)
            return "network=unknown";
        if (network.Attempts == 0 && network.ActiveReconnects == 0)
            return "network=idle attempts=0";
        return $"network=attempts:{network.Attempts} ok:{network.Successes} failed:{network.Failures} " +
               $"gaveup:{network.GiveUps} active:{network.ActiveReconnects}";
    }

    private static string Truncate(string? text, int max) =>
        string.IsNullOrEmpty(text) ? "-" : text.Length <= max ? text : text[..max] + "…";

    private static string Format(TimeSpan value) {
        var seconds = (int)Math.Max(0, value.TotalSeconds);
        return seconds < 60 ? $"{seconds}s" : $"{seconds / 60}m{seconds % 60:00}s";
    }

    /// <summary>一次任务的升级上下文 — 开票据时的快照，供文本与通知带出票据/确认/恢复信息。</summary>
    private sealed record EscalationNotes(
        string? TicketId, ToolTaskEscalationState TicketState, string? ConfirmedAction,
        ToolTaskRecoveryAction Action, string? RecoveryNote);

    /// <summary>进行中的升级票据状态机、升级时间与最近恢复备注。</summary>
    private sealed class EscalationInfo(DateTimeOffset raisedAt) {
        /// <summary>票据状态机。</summary>
        public ToolTaskEscalationStateMachine Machine { get; } = new();

        /// <summary>升级首次发生时间。</summary>
        public DateTimeOffset RaisedAt { get; } = raisedAt;

        /// <summary>自动恢复结果备注。</summary>
        public string? RecoveryNote { get; set; }
    }
}