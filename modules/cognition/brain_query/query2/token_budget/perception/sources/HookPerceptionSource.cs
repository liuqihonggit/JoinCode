namespace Core.Query.Perception;

/// <summary>
/// 钩子感知源 — 收集执行失败/取消的钩子结果，按必达事件投递（ADR 0217）。
/// <para>
/// 不依赖高噪声的 HookExecutionEvent 全量流：由 <see cref="IHookFailureSink"/> 只上报失败，
/// 成功钩子不产生任何感知噪声。
/// </para>
/// </summary>
public sealed class HookPerceptionSource : IPerceptionSource {
    private readonly IHookFailureSink? _failures;

    /// <summary>
    /// 创建钩子感知源。
    /// </summary>
    /// <param name="failures">钩子失败汇聚点（可选；未装配时源返回空）。</param>
    public HookPerceptionSource(IHookFailureSink? failures = null) {
        _failures = failures;
    }

    /// <inheritdoc />
    public string Name => "hook";

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.Hook;

    /// <inheritdoc />
    public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        if (_failures is null) {
            return Task.FromResult(PerceptionSourceResult.Empty);
        }

        var events = new List<PerceptionEvent>();
        while (_failures.TryDequeue(out var failure)) {
            events.Add(new PerceptionEvent {
                EventId = $"hook-failure:{failure.HookName}:{failure.EndedAt:O}",
                Kind = PerceptionSourceKind.Hook,
                Severity = PerceptionEventSeverity.MustDeliver,
                Text = $"钩子 {failure.HookName}（{failure.HookEvent}）执行{OutcomeLabel(failure.Outcome)}：{Detail(failure.Detail)}",
                CapturedAt = failure.EndedAt,
            });
        }

        return Task.FromResult(new PerceptionSourceResult { Events = events });
    }

    /// <summary>失败类别短标签。</summary>
    private static string OutcomeLabel(HookOutcome outcome) => outcome switch {
        HookOutcome.Blocking => "被阻断",
        HookOutcome.Cancelled => "取消",
        _ => "失败",
    };

    /// <summary>错误详情兜底。</summary>
    private static string Detail(string? detail) => string.IsNullOrWhiteSpace(detail) ? "无输出" : detail;
}