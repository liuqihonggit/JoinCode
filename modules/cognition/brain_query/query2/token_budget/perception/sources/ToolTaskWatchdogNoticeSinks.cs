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
    string? TicketId,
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

/// <summary>通知投递分发器 — 按优先级依次尝试投递槽，单槽异常记录后继续回退。</summary>
public sealed class ToolTaskWatchdogNoticeDispatcher {
    private readonly IReadOnlyList<IToolTaskWatchdogNoticeSink> _sinks;

    /// <summary>按投递槽集合创建分发器（内部按 <see cref="IToolTaskWatchdogNoticeSink.Priority"/> 排序）。</summary>
    /// <param name="sinks">通知投递槽集合。</param>
    public ToolTaskWatchdogNoticeDispatcher(IEnumerable<IToolTaskWatchdogNoticeSink> sinks) {
        ArgumentNullException.ThrowIfNull(sinks);
        _sinks = sinks
            .OrderBy(static sink => sink.Priority)
            .ThenBy(static sink => sink.Name, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>按旧构造参数组装默认回退链：先主动唤醒，再落邮箱兜底。</summary>
    /// <param name="waker">后台事件唤醒器（可选）。</param>
    /// <param name="mailbox">代理通知队列（可选）。</param>
    public static ToolTaskWatchdogNoticeDispatcher CreateDefault(IAgentWaker? waker, IAgentNotificationQueue? mailbox) =>
        new([new AgentWakerNoticeSink(waker), new MailboxNoticeSink(mailbox)]);

    /// <summary>分发通知；遇到 Handled 或链耗尽即结束。</summary>
    /// <param name="notice">待投递通知。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task DispatchAsync(ToolTaskWatchdogNotice notice, CancellationToken cancellationToken) {
        foreach (var sink in _sinks) {
            try {
                var outcome = await sink.TryDeliverAsync(notice, cancellationToken).ConfigureAwait(false);
                if (outcome is ToolTaskWatchdogSinkOutcome.Handled)
                    return;
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch (Exception ex) {
                Diag.WriteLine($"[WATCHDOG] notice sink failed sink={sink.Name}: {ex.Message}");
            }
        }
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
    public int Priority => 10;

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
        if (string.IsNullOrWhiteSpace(snapshot.SessionId)) {
            Diag.WriteLine($"[WATCHDOG] wake {prefix} skipped task={snapshot.TaskId} reason=no-session");
            return Task.FromResult(notice.Level is ToolTaskWatchdogNoticeLevel.Suspect
                ? ToolTaskWatchdogSinkOutcome.Handled
                : ToolTaskWatchdogSinkOutcome.Fallback);
        }
        return DeliverAsync(notice, prefix, snapshot.SessionId, cancellationToken);
    }

    private async Task<ToolTaskWatchdogSinkOutcome> DeliverAsync(
        ToolTaskWatchdogNotice notice, string prefix, string sessionId, CancellationToken cancellationToken) {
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
    public int Priority => 20;

    /// <inheritdoc />
    public Task<ToolTaskWatchdogSinkOutcome> TryDeliverAsync(
        ToolTaskWatchdogNotice notice, CancellationToken cancellationToken) {
        if (_mailbox is null)
            return Task.FromResult(ToolTaskWatchdogSinkOutcome.Handled);

        if (notice.Level is ToolTaskWatchdogNoticeLevel.Suspect) {
            _mailbox.EnqueueNotice(
                SubAgentContext.Current?.AgentId,
                $"<watchdog task_id=\"{notice.Snapshot.TaskId}\" action=\"inspect\">" +
                $"{System.Security.SecurityElement.Escape(notice.Text)}</watchdog>",
                $"watchdog:{notice.Snapshot.TaskId}",
                NoticeKind.Warning,
                notice.Snapshot.TaskId);
        } else {
            var ticketId = notice.TicketId ?? $"escalation:{notice.Snapshot.TaskId}";
            _mailbox.EnqueueNotice(
                SubAgentContext.Current?.AgentId,
                $"<watchdog task_id=\"{notice.Snapshot.TaskId}\" ticket=\"{ticketId}\" action=\"{notice.Action}\" " +
                $"allowed=\"cancel,wait,retry,switch_tool\">{System.Security.SecurityElement.Escape(notice.Text)}</watchdog>",
                $"watchdog:{notice.Snapshot.TaskId}",
                NoticeKind.HardLimit,
                notice.Snapshot.TaskId);
        }
        return Task.FromResult(ToolTaskWatchdogSinkOutcome.Handled);
    }
}