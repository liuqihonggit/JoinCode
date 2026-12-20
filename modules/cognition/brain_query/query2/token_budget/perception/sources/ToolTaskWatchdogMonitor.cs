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
/// 会话级常驻看门狗监控（ADR 0227）— 宿主级单例协调器：跨查询持有状态仓、定时扫描并驱动唤醒/开票/恢复；
/// 证据收集与通知投递委托给可替换零件链，同时实现工具面需要的查询/确认契约。
/// <para>状态迁移全部走 CAS：首次 Suspect/Escalated 才触发唤醒/开票/入队/恢复，重复扫描与并发步首投影不会重复播报。</para>
/// </summary>
public sealed class ToolTaskWatchdogMonitor : IToolTaskWatchdogMonitor {
    private readonly IToolTaskHost _host;
    private readonly ToolTaskWatchdogOptions _options;
    private readonly ToolTaskWatchdogPolicyChain _policies;
    private readonly ToolTaskWatchdogRegistry _registry = new();
    private readonly ConcurrentDictionary<string, UndeliveredNotice> _undelivered = new(StringComparer.Ordinal);
    private readonly ToolTaskWatchdogEvidenceCollector _evidence;
    private readonly ToolTaskWatchdogNoticeDispatcher _notices;
    private readonly ToolTaskWatchdogCompletionNotifier _completion;
    private readonly ToolTaskRecoveryExecutor? _recovery;
    private readonly Func<DateTimeOffset> _now;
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
    /// <param name="evidenceProbes">证据探针零件集合（DI 注入；null 时按旧构造参数自建默认探针）。</param>
    /// <param name="noticeSinks">通知投递槽零件集合（DI 注入；null 时按 waker/mailbox 自建默认回退链）。</param>
    public ToolTaskWatchdogMonitor(
        IToolTaskHost host,
        ToolTaskWatchdogOptions? options = null,
        IAgentWaker? waker = null,
        ISystemActuatorRegistry? systemActuator = null,
        IAgentNotificationQueue? mailbox = null,
        ILockWaitProbe? lockProbe = null,
        INetworkReconnectProbe? networkProbe = null,
        ToolTaskRecoveryExecutor? recovery = null,
        IEnumerable<IToolTaskWatchdogEvidenceProbe>? evidenceProbes = null,
        IEnumerable<IToolTaskWatchdogNoticeSink>? noticeSinks = null) {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        var explicitOptions = options is not null;
        _options = options ?? ToolTaskWatchdogOptions.FromFeatureFlags();
        _policies = new ToolTaskWatchdogPolicyChain(_options.SuspectAfter, _options.EscalateAfter);
        _now = _options.Now ?? (static () => DateTimeOffset.UtcNow);
        _evidence = evidenceProbes is null
            ? ToolTaskWatchdogEvidenceCollector.CreateDefault(systemActuator, mailbox, lockProbe, networkProbe)
            : new ToolTaskWatchdogEvidenceCollector(evidenceProbes);
        _notices = noticeSinks is null
            ? ToolTaskWatchdogNoticeDispatcher.CreateDefault(waker, mailbox)
            : new ToolTaskWatchdogNoticeDispatcher(noticeSinks);
        _completion = new ToolTaskWatchdogCompletionNotifier(_host, waker, mailbox);
        _recovery = ResolveRecovery(_host, _options, explicitOptions, recovery);
    }

    private static ToolTaskRecoveryExecutor? ResolveRecovery(
        IToolTaskHost host, ToolTaskWatchdogOptions options, bool explicitOptions, ToolTaskRecoveryExecutor? injected) {
        if (explicitOptions)
            return injected ?? (options.EnableAutoRecovery
                ? new ToolTaskRecoveryExecutor(host, options.RecoveryMaxAttempts)
                : null);
        if (!JccFeatureFlags.ToolWatchdogAutoRecoveryEnabled)
            return null;
        return injected ?? new ToolTaskRecoveryExecutor(
            host, FeatureFlagCatalog.GetInt("PerceptionSession.WatchdogRecoveryMaxAttempts"));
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
        var activeTasks = new HashSet<string>(StringComparer.Ordinal);
        foreach (var snapshot in _host.List()) {
            if (snapshot.Status == ToolTaskStatus.Running)
                activeTasks.Add(snapshot.TaskId);
            var perceptionEvent = await ProcessSnapshotAsync(snapshot, cancellationToken).ConfigureAwait(false);
            if (perceptionEvent is not null)
                events.Add(perceptionEvent);
        }
        AppendUndeliveredEvents(events, activeTasks);
        return events;
    }

    private void AppendUndeliveredEvents(List<PerceptionEvent> events, HashSet<string> activeTasks) {
        foreach (var entry in _undelivered.Values) {
            if (!activeTasks.Contains(entry.TaskId)) {
                _undelivered.TryRemove(entry.TaskId, out _);
                continue;
            }
            events.RemoveAll(e => e.Marker == $"watchdog:{entry.TaskId}"
                || e.Marker == $"watchdog-escalated:{entry.TaskId}");
            events.Add(BuildUndeliveredEvent(entry));
        }
    }

    private static PerceptionEvent BuildUndeliveredEvent(UndeliveredNotice notice) {
        var eventKey = $"watchdog-undelivered:{notice.TaskId}:{notice.Level}";
        var attempts = notice.Attempts.Count == 0
            ? "-"
            : string.Join(",", notice.Attempts.Select(static a => $"{a.Sink}:{a.Outcome}"));
        return new PerceptionEvent {
            EventId = eventKey,
            Marker = eventKey,
            Kind = PerceptionSourceKind.Background,
            Severity = PerceptionEventSeverity.MustNotify,
            Text = $"[看门狗通知未送达兜底] 后台任务 {notice.TaskId}（{notice.ToolName}）{notice.Level} 通知经通知链仍未送达" +
                   $"（attempts=[{attempts}]），已转入步首必达投影。{notice.Text}",
        };
    }

    private async Task<PerceptionEvent?> ProcessSnapshotAsync(
        ToolTaskSnapshot snapshot, CancellationToken cancellationToken) {
        _registry.SetSession(snapshot.TaskId, snapshot.SessionId);
        if (snapshot.Status != ToolTaskStatus.Running) {
            CloseTerminal(snapshot);
            return null;
        }

        var decision = _policies.Evaluate(snapshot);
        var machine = _registry.GetOrAddHealth(snapshot.TaskId);
        var unhealthy = decision is not ToolTaskWatchdogDecision.Healthy;
        var firstSuspect = unhealthy && machine.TryTransit(ToolTaskHealthOperation.MarkSuspect);
        if (unhealthy)
            machine.TryTransit(ToolTaskHealthOperation.Diagnose);
        var escalatedNow = decision is ToolTaskWatchdogDecision.Escalate
            && machine.TryTransit(ToolTaskHealthOperation.Escalate);
        if (!unhealthy)
            return null;

        var notes = escalatedNow
            ? RaiseEscalation(snapshot)
            : CurrentNotes(snapshot, machine.Phase);
        _registry.SetRecommendation(snapshot.TaskId, notes.Action);
        var text = await BuildTextAsync(snapshot, machine.Phase, notes, cancellationToken).ConfigureAwait(false);
        var escalated = machine.Phase is ToolTaskHealthState.Escalated;
        // 升级态使用独立事件键：否则 Suspect 的 Advisory 渲染记账会按 ReNotify 间隔压掉首次升级必达提示。
        var eventKey = escalated ? $"watchdog-escalated:{snapshot.TaskId}" : $"watchdog:{snapshot.TaskId}";
        var perceptionEvent = new PerceptionEvent {
            EventId = eventKey,
            Marker = eventKey,
            Kind = PerceptionSourceKind.Background,
            Severity = escalated
                ? PerceptionEventSeverity.MustNotify
                : PerceptionEventSeverity.Advisory,
            Text = text,
        };
        await NotifyAsync(snapshot, escalatedNow, firstSuspect, text, notes, cancellationToken).ConfigureAwait(false);
        return perceptionEvent;
    }

    private async Task NotifyAsync(
        ToolTaskSnapshot snapshot, bool escalatedNow, bool firstSuspect, string text,
        EscalationNotes notes, CancellationToken cancellationToken) {
        ToolTaskWatchdogNoticeLevel level;
        if (escalatedNow) {
            level = ToolTaskWatchdogNoticeLevel.Escalated;
        } else if (firstSuspect) {
            Diag.WriteLine($"[WATCHDOG] suspect task={snapshot.TaskId} elapsed={ToolTaskWatchdogText.Format(snapshot.Elapsed)}");
            level = ToolTaskWatchdogNoticeLevel.Suspect;
        } else {
            return;
        }

        var notice = new ToolTaskWatchdogNotice(snapshot, level, text, notes.TicketId, notes.Action);
        var result = await _notices.DispatchWithTraceAsync(notice, cancellationToken).ConfigureAwait(false);
        if (result.Outcome == "delivered") {
            _undelivered.TryRemove(snapshot.TaskId, out _);
            return;
        }
        _undelivered[snapshot.TaskId] = new UndeliveredNotice(
            snapshot.TaskId, snapshot.ToolName, snapshot.SessionId, level, text, notes.Action, result.Attempts);
    }

    /// <inheritdoc />
    public ToolTaskWatchdogStatus? TryGetStatus(string taskId) => _registry.TryGetStatus(taskId);

    /// <inheritdoc />
    public IReadOnlyList<ToolTaskWatchdogStatus> ListStatuses(string? sessionId = null) {
        var statuses = new List<ToolTaskWatchdogStatus>();
        foreach (var snapshot in _host.List(sessionId)) {
            if (_registry.TryGetStatus(snapshot.TaskId) is { } status)
                statuses.Add(status);
        }
        return statuses;
    }

    /// <summary>查询某任务的升级票据（诊断/工具面）；未升级或已关单返回 null。</summary>
    /// <param name="taskId">任务句柄。</param>
    public ToolTaskEscalationTicket? TryGetTicket(string taskId) => _registry.TryGetTicket(taskId);

    /// <summary>显式确认升级票据（AI/用户选定处置动作后调用）；票据不存在或已确认返回 false。</summary>
    /// <param name="taskId">任务句柄。</param>
    /// <param name="action">确认的处置动作（如 <c>cancel</c> / <c>wait</c> / <c>retry</c>）。</param>
    public bool TryConfirmTicket(string taskId, string action) => _registry.TryConfirmTicket(taskId, action);

    /// <summary>清空指定会话的监控状态（会话翻页/结束清理时调用；不负责取消宿主任务）。</summary>
    /// <param name="sessionId">会话 id。</param>
    public void ClearSession(string sessionId) {
        foreach (var entry in _undelivered.Values) {
            if (string.Equals(entry.SessionId, sessionId, StringComparison.Ordinal))
                _undelivered.TryRemove(entry.TaskId, out _);
        }
        _registry.ClearSession(sessionId);
    }

    /// <summary>清空全部监控状态（宿主收尾兜底）。</summary>
    public void ClearAll() {
        _undelivered.Clear();
        _registry.ClearAll();
    }

    /// <summary>首次升级：开票据，并按幂等分类决定是否执行受限自动恢复。</summary>
    private EscalationNotes RaiseEscalation(ToolTaskSnapshot snapshot) {
        var escalation = _registry.GetOrAddEscalation(snapshot.TaskId, _now());
        escalation.Machine.TryTransit(ToolTaskEscalationOperation.Raise);
        var action = ToolTaskRecoveryAdvisor.Recommend(snapshot, ToolTaskHealthState.Escalated);
        var recoveryNote = TryAutoRecover(snapshot, action);
        if (recoveryNote is not null)
            escalation.RecoveryNote = recoveryNote;
        var ticketId = ToolTaskWatchdogRegistry.TicketIdFor(snapshot.TaskId);
        Diag.WriteLine($"[WATCHDOG] escalated task={snapshot.TaskId} ticket={ticketId} " +
                       $"action={action} elapsed={ToolTaskWatchdogText.Format(snapshot.Elapsed)} recovery={recoveryNote ?? "-"}");
        return new EscalationNotes(ticketId, escalation.Machine.Phase, escalation.Machine.ConfirmedAction, action, recoveryNote);
    }

    private string? TryAutoRecover(ToolTaskSnapshot snapshot, ToolTaskRecoveryAction action) {
        if (_recovery is null || action is not ToolTaskRecoveryAction.Retry)
            return null;
        if (_recovery.TryRecover(snapshot, _completion.Schedule) is { } restarted) {
            Diag.WriteLine($"[WATCHDOG] auto-recovery restarted task={snapshot.TaskId} -> {restarted.TaskId} attempt={snapshot.Attempt + 1}");
            return $"auto-recovery=restarted {restarted.TaskId} attempt={snapshot.Attempt + 1}";
        }
        return "auto-recovery=skipped";
    }

    private EscalationNotes CurrentNotes(ToolTaskSnapshot snapshot, ToolTaskHealthState state) {
        var action = ToolTaskRecoveryAdvisor.Recommend(snapshot, state);
        if (_registry.TryGetEscalation(snapshot.TaskId, out var escalation) && escalation is not null)
            return new EscalationNotes(
                ToolTaskWatchdogRegistry.TicketIdFor(snapshot.TaskId), escalation.Machine.Phase,
                escalation.Machine.ConfirmedAction, action, escalation.RecoveryNote);
        return new EscalationNotes(null, ToolTaskEscalationState.None, null, action, null);
    }

    /// <summary>任务终态：把已开票据按终态确认并关单（取消/完成/失败都是可观察的确认结果），并清掉监控状态。</summary>
    private void CloseTerminal(ToolTaskSnapshot snapshot) {
        _undelivered.TryRemove(snapshot.TaskId, out _);
        var escalation = _registry.TakeTerminal(snapshot.TaskId);
        if (escalation is null)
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

    private async Task<string> BuildTextAsync(
        ToolTaskSnapshot snapshot, ToolTaskHealthState state, EscalationNotes notes, CancellationToken cancellationToken) {
        var elapsed = ToolTaskWatchdogText.Format(snapshot.Elapsed);
        var suspended = snapshot.Suspended > TimeSpan.Zero
            ? $"，其中睡眠/挂起 {ToolTaskWatchdogText.Format(snapshot.Suspended)} 已剔除"
            : string.Empty;
        var action = state is ToolTaskHealthState.Escalated
            ? "建议立即检查进程/锁/邮箱/网络证据；确认死锁或进程异常后 tool_task_cancel，或改用其他工具；不要静默重试写入。"
            : "先用 tool_task_wait/output 看进度；若长时间无进展，检查进程/锁/通信是否异常。";
        var evidence = await _evidence.CollectAsync(snapshot, cancellationToken).ConfigureAwait(false);
        var ticket = notes.TicketId is null
            ? string.Empty
            : $"，升级票据 {notes.TicketId} 状态 {notes.TicketState}" +
              (notes.ConfirmedAction is null ? string.Empty : $"（已确认 {notes.ConfirmedAction}）");
        var recovery = notes.RecoveryNote is null ? string.Empty : $"，{notes.RecoveryNote}";
        var policy = state is ToolTaskHealthState.Escalated
            ? "写入/未知类仅建议，不自动执行"
            : "仅建议，不自动执行";
        return $"后台任务 {snapshot.TaskId}（{snapshot.ToolName}）已运行 {elapsed}{suspended}，" +
               $"健康态 {state}。{evidence}。恢复建议={notes.Action}（{policy}）{ticket}{recovery}。{action}";
    }

    /// <summary>一次任务的升级上下文 — 开票据时的快照，供文本与通知带出票据/确认/恢复信息。</summary>
    private sealed record EscalationNotes(
        string? TicketId, ToolTaskEscalationState TicketState, string? ConfirmedAction,
        ToolTaskRecoveryAction Action, string? RecoveryNote);

    /// <summary>通知链耗尽后保留的未送达记录 — 供步首投影兜底为 MustNotify 事件。</summary>
    private sealed record UndeliveredNotice(
        string TaskId, string ToolName, string? SessionId, ToolTaskWatchdogNoticeLevel Level,
        string Text, ToolTaskRecoveryAction Action, IReadOnlyList<WatchdogNoticeDeliveryAttempt> Attempts);
}