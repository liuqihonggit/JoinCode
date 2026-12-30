namespace Core.Query.Perception;

/// <summary>看门狗通知级别 — Suspect 可回退告警，Escalated 必须送达硬上限通知。</summary>
public enum ToolTaskWatchdogNoticeLevel {
    /// <summary>首次 Suspect 提示。</summary>
    Suspect,
    /// <summary>首次 Escalated 升级提示。</summary>
    Escalated,
}

/// <summary>通知投递槽结果 — Handled 终止回退链，Fallback 交给下一槽。</summary>
public enum ToolTaskWatchdogSinkOutcome {
    /// <summary>本槽已处理或按语义无需继续投递。</summary>
    Handled,
    /// <summary>本槽未处理，继续回退。</summary>
    Fallback,
}

/// <summary>看门狗待投递通知 — 携带任务快照、级别、正文与票据上下文。</summary>
/// <param name="Snapshot">任务快照。</param>
/// <param name="Level">通知级别。</param>
/// <param name="Text">通知正文。</param>
/// <param name="TicketId">升级票据号（Suspect 为 null）。</param>
/// <param name="Action">恢复建议动作。</param>
public sealed record ToolTaskWatchdogNotice(
    ToolTaskSnapshot Snapshot,
    ToolTaskWatchdogNoticeLevel Level,
    string Text,
    TicketId? TicketId,
    ToolTaskRecoveryAction Action);

/// <summary>看门狗通知投递槽 — 按显式优先级组成回退链。</summary>
public interface IToolTaskWatchdogNoticeSink {
    /// <summary>投递槽名（诊断用）。</summary>
    string Name { get; }

    /// <summary>优先级（越小越先尝试）；不依赖 YAML 行序。</summary>
    int Priority { get; }

    /// <summary>尝试投递；返回 Handled 终止回退，Fallback 交给下一槽。</summary>
    /// <param name="notice">待投递通知。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<ToolTaskWatchdogSinkOutcome> TryDeliverAsync(ToolTaskWatchdogNotice notice, CancellationToken cancellationToken);
}

/// <summary>看门狗通知投递尝试轨迹。</summary>
/// <param name="Sink">投递槽名。</param>
/// <param name="Priority">投递槽优先级。</param>
/// <param name="Outcome">结果：handled/fallback/failed。</param>
/// <param name="Reason">失败原因（仅 failed 有值）。</param>
public sealed record WatchdogNoticeDeliveryAttempt(string Sink, int Priority, string Outcome, string? Reason);

/// <summary>看门狗通知投递结果（含逐槽轨迹）。</summary>
/// <param name="Outcome">整体结果：delivered/exhausted。</param>
/// <param name="DeliveredBy">实际交付的投递槽名（exhausted 时为 null）。</param>
/// <param name="Attempts">按实际尝试顺序记录的轨迹。</param>
public sealed record WatchdogNoticeDispatchResult(
    string Outcome,
    string? DeliveredBy,
    IReadOnlyList<WatchdogNoticeDeliveryAttempt> Attempts);

/// <summary>通知投递分发器 — 按 YAML 链顺序尝试投递槽，单槽异常记录后继续回退并把每次尝试写入轨迹。</summary>
public sealed class ToolTaskWatchdogNoticeDispatcher {
    private readonly IReadOnlyList<IToolTaskWatchdogNoticeSink> _sinks;
    private readonly WatchdogNoticeSinkData _data;

    /// <summary>按投递槽集合创建分发器（内置槽按 <c>watchdog_notice_sinks.yml</c> 链顺序，自定义槽按 Priority 追加）。</summary>
    /// <param name="sinks">通知投递槽集合。</param>
    public ToolTaskWatchdogNoticeDispatcher(IEnumerable<IToolTaskWatchdogNoticeSink> sinks)
        : this(sinks, WatchdogNoticeSinkData.Default) { }

    internal ToolTaskWatchdogNoticeDispatcher(
        IEnumerable<IToolTaskWatchdogNoticeSink> sinks,
        WatchdogNoticeSinkData data) {
        ArgumentNullException.ThrowIfNull(sinks);
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        _sinks = BuildOrderedSinks(sinks, data);
    }

    private static IReadOnlyList<IToolTaskWatchdogNoticeSink> BuildOrderedSinks(
        IEnumerable<IToolTaskWatchdogNoticeSink> sinks,
        WatchdogNoticeSinkData data) {
        var byName = new Dictionary<string, IToolTaskWatchdogNoticeSink>(StringComparer.Ordinal);
        foreach (var sink in sinks) {
            if (!byName.TryAdd(sink.Name, sink)) {
                throw new InvalidOperationException($"[WATCHDOG-SINKS] 重复的投递槽名 '{sink.Name}'");
            }
        }
        var configured = data.Chain.ToHashSet(StringComparer.Ordinal);
        var ordered = new List<IToolTaskWatchdogNoticeSink>(byName.Count);
        foreach (var name in data.Chain) {
            if (byName.TryGetValue(name, out var sink)) ordered.Add(sink);
        }
        foreach (var sink in byName.Values
            .Where(sink => !configured.Contains(sink.Name))
            .OrderBy(static sink => sink.Priority)
            .ThenBy(static sink => sink.Name, StringComparer.Ordinal)) {
            ordered.Add(sink);
        }
        return ordered;
    }

    /// <summary>按旧构造参数组装默认回退链：先主动唤醒，再落邮箱兜底。</summary>
    /// <param name="waker">后台事件唤醒器（可选）。</param>
    /// <param name="mailbox">代理通知队列（可选）。</param>
    public static ToolTaskWatchdogNoticeDispatcher CreateDefault(IAgentWaker? waker, IAgentNotificationQueue? mailbox) =>
        new([new AgentWakerNoticeSink(waker), new MailboxNoticeSink(mailbox)]);

    /// <summary>分发通知；遇到 Handled 或链耗尽即结束（轨迹由 <see cref="DispatchWithTraceAsync"/> 提供）。</summary>
    /// <param name="notice">待投递通知。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task DispatchAsync(ToolTaskWatchdogNotice notice, CancellationToken cancellationToken) {
        await DispatchWithTraceAsync(notice, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>分发通知并返回逐槽投递轨迹；链耗尽时输出诊断并返回 exhausted。</summary>
    /// <param name="notice">待投递通知。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>投递结果与轨迹。</returns>
    public async Task<WatchdogNoticeDispatchResult> DispatchWithTraceAsync(
        ToolTaskWatchdogNotice notice, CancellationToken cancellationToken) {
        ArgumentNullException.ThrowIfNull(notice);
        var attempts = new List<WatchdogNoticeDeliveryAttempt>(_sinks.Count);
        foreach (var sink in _sinks) {
            try {
                var outcome = await sink.TryDeliverAsync(notice, cancellationToken).ConfigureAwait(false);
                if (outcome is ToolTaskWatchdogSinkOutcome.Handled) {
                    attempts.Add(new WatchdogNoticeDeliveryAttempt(sink.Name, sink.Priority, "handled", null));
                    return new WatchdogNoticeDispatchResult("delivered", sink.Name, attempts);
                }
                attempts.Add(new WatchdogNoticeDeliveryAttempt(sink.Name, sink.Priority, "fallback", null));
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch (Exception ex) {
                attempts.Add(new WatchdogNoticeDeliveryAttempt(
                    sink.Name, sink.Priority, "failed", $"{ex.GetType().Name}: {ex.Message}"));
                Diag.WriteLine($"[WATCHDOG] notice sink failed sink={sink.Name}: {ex.Message}");
            }
        }
        var summary = string.Join(",", attempts.Select(static a => $"{a.Sink}:{a.Outcome}"));
        Diag.WriteLine($"[WATCHDOG] notice exhausted task={notice.Snapshot.TaskId} level={notice.Level} attempts=[{summary}]");
        return new WatchdogNoticeDispatchResult("exhausted", null, attempts);
    }
}

/// <summary>主动唤醒投递槽 — 优先经 <see cref="IAgentWaker"/> 开轮或轮内注入。</summary>
public sealed class AgentWakerNoticeSink : IToolTaskWatchdogNoticeSink {
    private readonly IAgentWaker? _waker;

    /// <summary>创建主动唤醒投递槽。</summary>
    /// <param name="waker">后台事件唤醒器（可选；未装配记录 skipped）。</param>
    public AgentWakerNoticeSink(IAgentWaker? waker = null) {
        _waker = waker;
    }

    /// <inheritdoc />
    public string Name => "agent-waker";

    /// <inheritdoc />
    public int Priority => WatchdogNoticeSinkData.Default.PriorityOrDefault("agent-waker", 10);

    /// <inheritdoc />
    public Task<ToolTaskWatchdogSinkOutcome> TryDeliverAsync(
        ToolTaskWatchdogNotice notice, CancellationToken cancellationToken) {
        var snapshot = notice.Snapshot;
        var prefix = notice.Level is ToolTaskWatchdogNoticeLevel.Suspect ? "suspect" : "escalated";
        if (_waker is null) {
            Diag.WriteLine($"[WATCHDOG] wake {prefix} skipped task={snapshot.TaskId} reason=waker-missing");
            return Task.FromResult(notice.Level is ToolTaskWatchdogNoticeLevel.Suspect
                ? ToolTaskWatchdogSinkOutcome.Handled
                : ToolTaskWatchdogSinkOutcome.Fallback);
        }
        if (snapshot.SessionId is not { } sid || sid.IsEmpty) {
            Diag.WriteLine($"[WATCHDOG] wake {prefix} skipped task={snapshot.TaskId} reason=no-session");
            return Task.FromResult(notice.Level is ToolTaskWatchdogNoticeLevel.Suspect
                ? ToolTaskWatchdogSinkOutcome.Handled
                : ToolTaskWatchdogSinkOutcome.Fallback);
        }
        return DeliverAsync(notice, prefix, sid, cancellationToken);
    }

    private async Task<ToolTaskWatchdogSinkOutcome> DeliverAsync(
        ToolTaskWatchdogNotice notice, string prefix, SessionId sessionId, CancellationToken cancellationToken) {
        var reason = notice.Level is ToolTaskWatchdogNoticeLevel.Suspect ? WakeReason.ToolWarning : WakeReason.ToolHardLimit;
        var outcome = await WakeAsync(sessionId, reason, notice.Text, cancellationToken).ConfigureAwait(false);
        Diag.WriteLine($"[WATCHDOG] wake {prefix} task={notice.Snapshot.TaskId} session={sessionId} outcome={outcome}");
        if (outcome is WakeOutcome.StartedTurn)
            return ToolTaskWatchdogSinkOutcome.Handled;
        if (notice.Level is ToolTaskWatchdogNoticeLevel.Escalated)
            return ToolTaskWatchdogSinkOutcome.Fallback;
        if (outcome is WakeOutcome.RunningNoop)
            return ToolTaskWatchdogSinkOutcome.Handled;
        return JccFeatureFlags.PerceptionEnabled
            ? ToolTaskWatchdogSinkOutcome.Handled
            : ToolTaskWatchdogSinkOutcome.Fallback;
    }

    private async Task<WakeOutcome> WakeAsync(
        SessionId sessionId, WakeReason reason, string text, CancellationToken cancellationToken) {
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
}

/// <summary>邮箱兜底投递槽 — 主动唤醒未开轮或无会话时把告警/升级 XML 入队。</summary>
public sealed class MailboxNoticeSink : IToolTaskWatchdogNoticeSink {
    private readonly IAgentNotificationQueue? _mailbox;

    /// <summary>创建邮箱兜底投递槽。</summary>
    /// <param name="mailbox">代理通知队列（可选；未装配时静默跳过）。</param>
    public MailboxNoticeSink(IAgentNotificationQueue? mailbox = null) {
        _mailbox = mailbox;
    }

    /// <inheritdoc />
    public string Name => "mailbox";

    /// <inheritdoc />
    public int Priority => WatchdogNoticeSinkData.Default.PriorityOrDefault("mailbox", 20);

    /// <inheritdoc />
    public Task<ToolTaskWatchdogSinkOutcome> TryDeliverAsync(
        ToolTaskWatchdogNotice notice, CancellationToken cancellationToken) {
        if (_mailbox is null) {
            Diag.WriteLine($"[WATCHDOG] mailbox skipped task={notice.Snapshot.TaskId} reason=mailbox-missing");
            return Task.FromResult(ToolTaskWatchdogSinkOutcome.Fallback);
        }

        if (notice.Level is ToolTaskWatchdogNoticeLevel.Suspect) {
            _mailbox.EnqueueNotice(
                SubAgentContext.Current?.AgentId,
                $"<watchdog task_id=\"{notice.Snapshot.TaskId}\" action=\"inspect\">" +
                $"{System.Security.SecurityElement.Escape(notice.Text)}</watchdog>",
                $"watchdog:{notice.Snapshot.TaskId}",
                NoticeKind.Warning,
                notice.Snapshot.TaskId.Value);
        } else {
            var ticketId = notice.TicketId;
            if (!ticketId.HasValue || ticketId.Value.IsEmpty)
                ticketId = TicketId.From($"escalation:{notice.Snapshot.TaskId}");
            _mailbox.EnqueueNotice(
                SubAgentContext.Current?.AgentId,
                $"<watchdog task_id=\"{notice.Snapshot.TaskId}\" ticket=\"{ticketId.Value}\" action=\"{notice.Action}\" " +
                $"allowed=\"cancel,wait,retry,switch_tool\">{System.Security.SecurityElement.Escape(notice.Text)}</watchdog>",
                $"watchdog:{notice.Snapshot.TaskId}",
                NoticeKind.HardLimit,
                notice.Snapshot.TaskId.Value);
        }
        return Task.FromResult(ToolTaskWatchdogSinkOutcome.Handled);
    }
}