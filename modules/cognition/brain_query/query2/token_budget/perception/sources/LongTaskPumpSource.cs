namespace Core.Query.Perception;

/// <summary>
/// 长任务目标复核泵送源 — 每小时提醒模型对照最初目标；发现偏航、无进展或未授权高风险操作时立即停手汇报。
/// <para>提示词正文按槽位 <see cref="PromptSlot.LongTaskPump"/> 自动装配（<c>resources/prompts/fragments/</c>，ADR 0269），本类只负责节奏与事件封装。
/// 用 <see cref="PerceptionEvent.Marker"/> 让压缩摘要保留条件；压缩掉标记后下一小时会重新泵入。</para>
/// </summary>
public sealed class LongTaskPumpSource : IPerceptionSource {
    /// <summary>稳定标记 — 压缩摘要保留它就不重复泵送。</summary>
    public const string Marker = PerceptionProviderIds.LongTaskPump;

    private readonly Func<TimeSpan> _activeElapsed;
    private readonly TimeSpan _interval;
    private TimeSpan _nextPump;

    /// <summary>
    /// 创建长任务目标复核源。
    /// </summary>
    /// <param name="activeElapsed">当前会话活跃时长提供器。</param>
    /// <param name="interval">泵送间隔（默认由配置传入 1 小时）。</param>
    public LongTaskPumpSource(Func<TimeSpan> activeElapsed, TimeSpan interval) {
        ArgumentNullException.ThrowIfNull(activeElapsed);
        if (interval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(interval), interval, "长任务自检间隔必须大于零");

        _activeElapsed = activeElapsed;
        _interval = interval;
        _nextPump = interval;
    }

    /// <inheritdoc />
    public string Name => PerceptionProviderIds.LongTaskPump;

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.System;

    /// <inheritdoc />
    public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        var elapsed = _activeElapsed();
        if (elapsed < _nextPump)
            return Task.FromResult(PerceptionSourceResult.Empty);

        // 即使一次收集跨过多个小时，也只产生一条“当前状态”提醒，避免一次注入多份重复文本。
        var buckets = elapsed.Ticks / _interval.Ticks;
        _nextPump = TimeSpan.FromTicks(_interval.Ticks * (buckets + 1));

        var eventText = PromptResourceLoader.Default.RenderSlot(PromptSlot.LongTaskPump, new Dictionary<string, string> {
            ["elapsed"] = FormatElapsed(elapsed),
        });

        return Task.FromResult(new PerceptionSourceResult {
            Events = [new PerceptionEvent {
                EventId = $"long-task-pump:{buckets}",
                Marker = Marker,
                Kind = PerceptionSourceKind.System,
                Severity = PerceptionEventSeverity.MustNotify,
                Text = eventText,
            }],
        });
    }

    private static string FormatElapsed(TimeSpan elapsed) {
        var totalMinutes = (int)elapsed.TotalMinutes;
        return totalMinutes < 60
            ? $"{totalMinutes} 分钟"
            : $"{totalMinutes / 60} 小时 {totalMinutes % 60} 分钟";
    }
}
