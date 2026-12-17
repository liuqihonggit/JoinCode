namespace Core.Query.Perception;

/// <summary>
/// 系统感知源 — 把睡眠/挂起恢复事件带入循环感知面（ADR 0217 / ADR 0177）。
/// <para>事件由 <see cref="IActiveRuntimeClock.SuspendedDetected"/> 触发，按必达投递一次。</para>
/// </summary>
public sealed class SystemPerceptionSource : IPerceptionSource, IDisposable {
    private readonly IActiveRuntimeClock? _clock;
    private readonly ConcurrentQueue<PerceptionEvent> _events = new();
    private readonly Action<TimeSpan> _handler;
    private readonly IDisposable? _clockSubscription;
    private int _disposed;

    /// <summary>
    /// 创建系统感知源并订阅活跃时钟。
    /// </summary>
    /// <param name="clock">活跃运行时时钟（可选）。</param>
    public SystemPerceptionSource(IActiveRuntimeClock? clock = null) {
        _clock = clock;
        _handler = OnSuspended;
        _clockSubscription = _clock?.SubscribeSuspendedDetected(_handler);
    }

    /// <inheritdoc />
    public string Name => "system";

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.System;

    /// <inheritdoc />
    public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        var events = new List<PerceptionEvent>();
        while (_events.TryDequeue(out var evt)) {
            events.Add(evt);
        }

        return Task.FromResult(new PerceptionSourceResult { Events = events });
    }

    /// <summary>缓存睡眠恢复通告 — 不计预算、不误杀后台任务。</summary>
    private void OnSuspended(TimeSpan gap) {
        _events.Enqueue(new PerceptionEvent {
            EventId = $"system-suspend:{DateTimeOffset.UtcNow.Ticks}",
            Kind = PerceptionSourceKind.System,
            Severity = PerceptionEventSeverity.MustDeliver,
            Text = $"检测到系统睡眠/挂起 {FormatGap(gap)}：已从活跃计时中剔除，后台任务不会因睡眠被判超时。",
        });
        Diag.WriteLine($"[PERCEPTION] suspend detected gap={gap.TotalSeconds:F0}s");
    }

    /// <summary>格式化时间缺口。</summary>
    private static string FormatGap(TimeSpan gap) {
        var seconds = (int)Math.Max(0, gap.TotalSeconds);
        return seconds < 60 ? $"{seconds}s" : $"{seconds / 60}m{seconds % 60:00}s";
    }

    /// <inheritdoc />
    public void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) {
            return;
        }

        _clockSubscription?.Dispose();
    }
}