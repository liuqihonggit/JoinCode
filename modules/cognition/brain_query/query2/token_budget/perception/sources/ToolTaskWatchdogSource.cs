namespace Core.Query.Perception;

/// <summary>
/// 后台任务健康看门狗 — 给出证据、恢复建议与升级票据；只有「升级态 + 只读幂等分类 + 尝试次数未达上限」
/// 才允许恢复执行器取消并重启一次，写入/未知/外部组永不自动重试，执行权仍在 AI/用户（ADR 0224 / ADR 0225）。
/// <para>证据包括：任务运行时长、挂起时长、状态、工具名、工具进度、shell 进程状态、MCP 状态、
/// 邮箱深度、锁等待与网络重连探针；探针未装配时明确写 unknown，不伪造数据。</para>
/// </summary>
public sealed class ToolTaskWatchdogSource : IPerceptionSource {
    private readonly IToolTaskHost? _host;
    private readonly ISystemActuatorRegistry? _systemActuator;
    private readonly IAgentNotificationQueue? _mailbox;
    private readonly ILockWaitProbe? _lockProbe;
    private readonly INetworkReconnectProbe? _networkProbe;
    private readonly ToolTaskRecoveryExecutor? _recovery;
    private readonly Func<DateTimeOffset> _now;
    private readonly ToolTaskWatchdogPolicyChain _policies;
    private readonly ConcurrentDictionary<string, ToolTaskHealthStateMachine> _states = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ToolTaskEscalation> _escalations = new(StringComparer.Ordinal);

    /// <summary>
    /// 创建看门狗感知源。
    /// </summary>
    /// <param name="host">任务宿主（可选；未装配时源不可用）。</param>
    /// <param name="suspectAfter">超过该活跃时长进入 Suspect。</param>
    /// <param name="escalateAfter">超过该活跃时长进入 Escalated。</param>
    /// <param name="now">当前时间提供器（测试可注假时钟；null=UtcNow）。</param>
    /// <param name="systemActuator">系统执行器任务表（可选；shell 任务状态证据）。</param>
    /// <param name="mailbox">代理通知队列（可选；邮箱深度证据与升级通知入队）。</param>
    /// <param name="lockProbe">锁等待探针（可选；未装配时证据写 <c>lock=unknown</c>）。</param>
    /// <param name="networkProbe">网络重连探针（可选；未装配时证据写 <c>network=unknown</c>）。</param>
    /// <param name="recovery">只读任务自动恢复执行器（可选；null 表示只给建议不自动执行）。</param>
    public ToolTaskWatchdogSource(
        IToolTaskHost? host, TimeSpan suspectAfter, TimeSpan escalateAfter,
        Func<DateTimeOffset>? now = null,
        ISystemActuatorRegistry? systemActuator = null,
        IAgentNotificationQueue? mailbox = null,
        ILockWaitProbe? lockProbe = null,
        INetworkReconnectProbe? networkProbe = null,
        ToolTaskRecoveryExecutor? recovery = null) {
        _host = host;
        _policies = new ToolTaskWatchdogPolicyChain(suspectAfter, escalateAfter);
        _now = now ?? (static () => DateTimeOffset.UtcNow);
        _systemActuator = systemActuator;
        _mailbox = mailbox;
        _lockProbe = lockProbe;
        _networkProbe = networkProbe;
        _recovery = recovery;
    }

    /// <inheritdoc />
    public string Name => "tool-task-watchdog";

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.Background;

    /// <inheritdoc />
    public async Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        if (_host is null)
            return PerceptionSourceResult.UnavailableResult;

        var events = new List<PerceptionEvent>();
        foreach (var snapshot in _host.List()) {
            if (snapshot.Status != ToolTaskStatus.Running) {
                _states.TryRemove(snapshot.TaskId, out _);
                CloseEscalation(snapshot);
                continue;
            }

            var machine = _states.GetOrAdd(snapshot.TaskId, static _ => new ToolTaskHealthStateMachine());
            var decision = _policies.Evaluate(snapshot);
            if (decision is not ToolTaskWatchdogDecision.Healthy) {
                machine.TryTransit(ToolTaskHealthOperation.MarkSuspect);
                machine.TryTransit(ToolTaskHealthOperation.Diagnose);
            }
            var escalatedNow = decision is ToolTaskWatchdogDecision.Escalate
                && machine.TryTransit(ToolTaskHealthOperation.Escalate);
            if (decision is ToolTaskWatchdogDecision.Healthy)
                continue;

            var notes = escalatedNow
                ? OnEscalated(snapshot)
                : CurrentNotes(snapshot, machine.Phase);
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

            if (escalatedNow)
                EnqueueEscalationNotice(snapshot, text, notes);
        }

        return new PerceptionSourceResult { Events = events };
    }

    /// <summary>查询某任务的升级票据（诊断/测试）；未升级或已关单返回 null。</summary>
    /// <param name="taskId">任务句柄。</param>
    public ToolTaskEscalationTicket? TryGetTicket(string taskId) {
        if (string.IsNullOrWhiteSpace(taskId) || !_escalations.TryGetValue(taskId, out var escalation))
            return null;

        return new ToolTaskEscalationTicket(
            TicketId(taskId), taskId, escalation.Machine.Phase, escalation.Machine.ConfirmedAction, escalation.RaisedAt);
    }

    /// <summary>显式确认升级票据（用户/AI 选定处置动作后调用）；票据不存在或已确认返回 false。</summary>
    /// <param name="taskId">任务句柄。</param>
    /// <param name="action">确认的处置动作（如 <c>cancel</c> / <c>retry</c> / <c>switch_tool</c>）。</param>
    public bool TryConfirmTicket(string taskId, string action) {
        if (string.IsNullOrWhiteSpace(taskId) || string.IsNullOrWhiteSpace(action))
            return false;
        if (!_escalations.TryGetValue(taskId, out var escalation) || !escalation.Machine.TryConfirm(action))
            return false;

        Diag.WriteLine($"[WATCHDOG] escalation confirmed task={taskId} action={action}");
        return true;
    }

    /// <summary>首次升级：开票据，并按幂等分类决定是否执行受限自动恢复。</summary>
    private EscalationNotes OnEscalated(ToolTaskSnapshot snapshot) {
        var escalation = _escalations.GetOrAdd(snapshot.TaskId, _ => new ToolTaskEscalation(_now()));
        escalation.Machine.TryTransit(ToolTaskEscalationOperation.Raise);
        var action = ToolTaskRecoveryAdvisor.Recommend(snapshot, ToolTaskHealthState.Escalated);
        var recoveryNote = TryAutoRecover(snapshot, action);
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
            return new EscalationNotes(TicketId(snapshot.TaskId), escalation.Machine.Phase, escalation.Machine.ConfirmedAction, action, null);
        return new EscalationNotes(null, ToolTaskEscalationState.None, null, action, null);
    }

    /// <summary>任务终态：把已开票据按终态确认并关单（取消/完成/失败都是可观察的确认结果）。</summary>
    private void CloseEscalation(ToolTaskSnapshot snapshot) {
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

    /// <summary>进行中的升级票据状态机与升级时间。</summary>
    private sealed class ToolTaskEscalation(DateTimeOffset raisedAt) {
        /// <summary>票据状态机。</summary>
        public ToolTaskEscalationStateMachine Machine { get; } = new();

        /// <summary>升级首次发生时间。</summary>
        public DateTimeOffset RaisedAt { get; } = raisedAt;
    }
}