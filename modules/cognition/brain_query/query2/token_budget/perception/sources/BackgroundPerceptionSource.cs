namespace Core.Query.Perception;

/// <summary>
/// 后台感知源 — 复用 <see cref="IBackgroundStatusDigest"/> 的四类运行中句柄与失联对账（ADR 0217）。
/// <para>不直接访问任何注册表，避免复制 BackgroundStatusDigestProvider 的收集口径。</para>
/// </summary>
public sealed class BackgroundPerceptionSource : IPerceptionSource {
    private readonly IBackgroundStatusDigest? _digest;

    /// <summary>
    /// 创建后台感知源。
    /// </summary>
    /// <param name="digest">后台现状投影（可选；未装配时源不可用）。</param>
    public BackgroundPerceptionSource(IBackgroundStatusDigest? digest = null) {
        _digest = digest;
    }

    /// <inheritdoc />
    public string Name => "background";

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.Background;

    /// <inheritdoc />
    public async Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        if (_digest is null) {
            return PerceptionSourceResult.UnavailableResult;
        }

        var snapshot = await _digest.CollectPerceptionAsync(cancellationToken).ConfigureAwait(false);
        var handles = snapshot.Running
            .Select(ToHandle)
            .ToList();
        var events = snapshot.Lost
            .Select(lost => new PerceptionEvent {
                EventId = $"background-lost:{lost.Handle}",
                Kind = PerceptionSourceKind.Background,
                Severity = PerceptionEventSeverity.MustDeliver,
                Text = $"后台进程已退出但登记仍在：{lost.Subject}（{lost.Handle}）。{lost.Detail}",
            })
            .ToList();
        return new PerceptionSourceResult { Handles = handles, Events = events };
    }

    /// <summary>把后台摘要句柄投影为统一感知句柄。</summary>
    private static PerceptionHandle ToHandle(RunningHandle handle) => new() {
        HandleId = handle.Handle,
        Kind = PerceptionSourceKind.Background,
        Subject = handle.Subject,
        ElapsedText = handle.ElapsedText,
        ActiveElapsed = handle.ActiveElapsed,
        StartedAt = handle.StartedAt,
        SameTargetCount = handle.SameTargetCount,
    };
}