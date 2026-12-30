namespace Core.Query.Perception;

/// <summary>
/// 感知独立进程源 — 用短超时读取 daemon 快照，映射为句柄/事件/条件评估；
/// daemon 不可达或超时显式降级为 <see cref="PerceptionSourceResult.UnavailableResult"/>，不阻塞本地快路径。
/// </summary>
internal sealed class DaemonPerceptionSource : IPerceptionSource {
    private static readonly HttpClient s_http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly string? _baseUrl;
    private readonly bool _available;
    private readonly SessionId _sessionId;
    private long _cursor;

    /// <summary>构造。</summary>
    /// <param name="baseUrl">daemon 基地址（不可用时为 null）。</param>
    /// <param name="available">daemon 是否可用。</param>
    /// <param name="sessionId">会话 ID。</param>
    public DaemonPerceptionSource(string? baseUrl, bool available, SessionId sessionId) {
        _baseUrl = baseUrl;
        _available = available;
        _sessionId = sessionId;
    }

    /// <inheritdoc />
    public string Name => PerceptionProviderIds.Daemon;

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.Remote;

    /// <inheritdoc />
    public async Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken) {
        if (!_available || string.IsNullOrWhiteSpace(_baseUrl)) {
            return PerceptionSourceResult.UnavailableResult;
        }

        var timeout = FeatureFlagCatalog.GetTimeSpan("PerceptionDaemon.SourceTimeoutMs");
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try {
            var url = $"{_baseUrl}{PerceptionDaemonRoutes.Snapshot}?session_id={Uri.EscapeDataString(_sessionId.Value)}&since={_cursor}";
            using var response = await s_http.GetAsync(url, timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) {
                Diag.WriteLine($"[PERCEPTION-DAEMON] snapshot HTTP {(int)response.StatusCode} session={_sessionId.Value}");
                return PerceptionSourceResult.UnavailableResult;
            }

            var json = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            var snapshot = RelaxedJsonSerializer.Deserialize<PerceptionDaemonSnapshotResponse>(json, PerceptionDaemonJsonContext.Default);
            if (snapshot is null) {
                return PerceptionSourceResult.UnavailableResult;
            }

            _cursor = Math.Max(_cursor, snapshot.Cursor);
            Diag.WriteLine($"[PERCEPTION-DAEMON] snapshot pid={snapshot.Pid} handles={snapshot.Handles.Count} events={snapshot.Events.Count} evals={snapshot.Evaluations.Count} cursor={snapshot.Cursor}");
            return new PerceptionSourceResult {
                Handles = snapshot.Handles.Select(ToHandle).ToList(),
                Events = snapshot.Events.Select(ToEvent).ToList(),
                Evaluations = snapshot.Evaluations.Select(ToEvaluation).ToList(),
            };
        } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            Diag.WriteLine($"[PERCEPTION-DAEMON] snapshot timeout ({timeout.TotalMilliseconds}ms) session={_sessionId.Value}");
            return PerceptionSourceResult.UnavailableResult;
        } catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException) {
            Diag.WriteLine($"[PERCEPTION-DAEMON] snapshot failed: {ex.GetType().Name}: {ex.Message}");
            return PerceptionSourceResult.UnavailableResult;
        }
    }

    private static PerceptionHandle ToHandle(PerceptionDaemonHandle handle) => new() {
        HandleId = handle.HandleId,
        Kind = ParseEnum(handle.Kind, PerceptionSourceKind.Remote),
        Subject = handle.Subject,
        ElapsedText = handle.ElapsedText,
        ActiveElapsed = TimeSpan.FromMilliseconds(Math.Max(0, handle.ActiveElapsedMs)),
        StartedAt = handle.StartedAt,
        SameTargetCount = Math.Max(1, handle.SameTargetCount),
        InspectHint = handle.InspectHint,
    };

    private static PerceptionEvent ToEvent(PerceptionDaemonEvent item) => new() {
        EventId = item.EventId,
        Kind = ParseEnum(item.Kind, PerceptionSourceKind.Remote),
        Severity = ParseEnum(item.Severity, PerceptionEventSeverity.MustDeliver),
        Text = item.Text,
        Marker = item.Marker,
        CapturedAt = item.CapturedAt,
    };

    private static PerceptionEvaluation ToEvaluation(PerceptionDaemonEvaluation item) => new() {
        RuleId = string.IsNullOrWhiteSpace(item.RuleId) ? PerceptionRuleIds.DaemonWatchesActive : item.RuleId,
        RuleVersion = string.IsNullOrWhiteSpace(item.RuleVersion) ? "1" : item.RuleVersion,
        SubjectKey = item.SubjectKey,
        Status = item.Status switch {
            "met" => PerceptionConditionStatus.Met,
            "not-met" => PerceptionConditionStatus.NotMet,
            _ => PerceptionConditionStatus.Unknown,
        },
        ReasonCode = item.ReasonCode,
        Eligible = item.Eligible,
        SuppressedReason = item.SuppressedReason,
    };

    private static TEnum ParseEnum<TEnum>(string? value, TEnum fallback) where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed) ? parsed : fallback;
}
