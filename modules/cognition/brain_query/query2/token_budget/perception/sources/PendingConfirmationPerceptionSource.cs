namespace Core.Query.Perception;

/// <summary>
/// 待确认感知源 — 把等待用户/远程确认的票据带入感知面（ADR 0217）。
/// <para>待确认事项不阻塞循环，但必须让模型看到“还有人在等它”，否则会重复发起同一调用。</para>
/// </summary>
public sealed class PendingConfirmationPerceptionSource : IPerceptionSource {
    private readonly IPendingConfirmationQueue? _queue;

    /// <summary>
    /// 创建待确认感知源。
    /// </summary>
    /// <param name="queue">待确认票据队列（可选；未装配时源返回空）。</param>
    public PendingConfirmationPerceptionSource(IPendingConfirmationQueue? queue = null) {
        _queue = queue;
    }

    /// <inheritdoc />
    public string Name => "pending-confirmation";

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.Remote;

    /// <inheritdoc />
    public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        if (_queue is null || !_queue.HasPending) {
            return Task.FromResult(PerceptionSourceResult.Empty);
        }

        var events = _queue.Snapshot()
            .Select(item => new PerceptionEvent {
                EventId = $"pending-confirm:{item.Id}",
                Kind = PerceptionSourceKind.Remote,
                Severity = PerceptionEventSeverity.MustNotify,
                Text = $"待确认操作：{item.ToolName} — {item.Reason}（票据 {item.Id}）",
                CapturedAt = item.CreatedAtUtc,
            })
            .ToList();
        return Task.FromResult(new PerceptionSourceResult { Events = events });
    }
}