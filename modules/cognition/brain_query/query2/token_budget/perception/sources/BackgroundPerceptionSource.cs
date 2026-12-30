namespace Core.Query.Perception;

/// <summary>
/// 后台任务统一感知源（DSG078 §9 万物皆后台）— 复用 <see cref="IBackgroundStatusDigest"/> 的五类运行中句柄与失联对账。
/// <para>
/// 主动感知：句柄携带 <see cref="PerceptionHandle.InspectHint"/>，并按运行中/失联生成带选项的推荐卡，
/// 让 AI 决定查看、等候、继续或重启；被动感知：每轮采集句柄投影与失联 MustDeliver 事件，不依赖 AI 先发问。
/// 不直接访问任何注册表，避免复制 BackgroundStatusDigestProvider 的收集口径。
/// </para>
/// </summary>
public sealed class BackgroundPerceptionSource : IPerceptionSource {
    private readonly IBackgroundStatusDigest? _digest;
    private readonly bool? _recommendationsEnabled;

    /// <summary>
    /// 创建后台感知源。
    /// </summary>
    /// <param name="digest">后台现状投影（可选；未装配时源不可用）。</param>
    /// <param name="recommendationsEnabled">是否启用结构化推荐；为空时读取开关（测试可显式注入）。</param>
    public BackgroundPerceptionSource(IBackgroundStatusDigest? digest = null, bool? recommendationsEnabled = null) {
        _digest = digest;
        _recommendationsEnabled = recommendationsEnabled;
    }

    /// <inheritdoc />
    public string Name => PerceptionProviderIds.Background;

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.Background;

    /// <inheritdoc />
    public async Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        if (_digest is null) {
            return PerceptionSourceResult.UnavailableResult;
        }

        var snapshot = await _digest.CollectPerceptionAsync(cancellationToken).ConfigureAwait(false);
        var recommendationsEnabled = _recommendationsEnabled ?? JccFeatureFlags.PerceptionRecommendationsEnabled;
        var evaluations = new List<PerceptionEvaluation>();
        var events = new List<PerceptionEvent>();
        AppendActiveEvaluationAndEvent(snapshot.Running, recommendationsEnabled, evaluations, events);
        AppendLostEvaluationsAndEvents(snapshot.Lost, recommendationsEnabled, evaluations, events);
        var handles = snapshot.Running.Select(ToHandle).ToList();
        return new PerceptionSourceResult { Handles = handles, Events = events, Evaluations = evaluations };
    }

    private static void AppendActiveEvaluationAndEvent(
        IReadOnlyList<RunningHandle> running, bool recommendationsEnabled,
        List<PerceptionEvaluation> evaluations, List<PerceptionEvent> events) {
        var hasRunning = running.Count > 0;
        evaluations.Add(new PerceptionEvaluation {
            RuleId = PerceptionRuleIds.BackgroundTasksActive,
            RuleVersion = RuleVersion(PerceptionRuleIds.BackgroundTasksActive),
            SubjectKey = PerceptionProviderIds.Background,
            Status = hasRunning ? PerceptionConditionStatus.Met : PerceptionConditionStatus.NotMet,
            ReasonCode = hasRunning ? "running-handles" : "no-running-handles",
            Eligible = hasRunning,
            SuppressedReason = hasRunning && !recommendationsEnabled ? "recommendations-disabled" : string.Empty,
        });
        if (!hasRunning || !recommendationsEnabled) return;

        var signature = StableSignature(running.Select(static handle => handle.Handle));
        events.Add(new PerceptionEvent {
            EventId = $"background-active:{signature}",
            Kind = PerceptionSourceKind.Background,
            Severity = PerceptionEventSeverity.Advisory,
            Text = $"后台有 {running.Count} 项在跑，可主动查看或等候。",
            Recommendation = PerceptionCatalog.Default.BuildRecommendation(
                PerceptionRuleIds.BackgroundTasksActive,
                RecommendationId.From($"rec-bg-active-{signature}"),
                BuildActiveBody(running)),
        });
    }

    private static void AppendLostEvaluationsAndEvents(
        IReadOnlyList<BackgroundLostHandle> lostHandles, bool recommendationsEnabled,
        List<PerceptionEvaluation> evaluations, List<PerceptionEvent> events) {
        foreach (var lost in lostHandles) {
            evaluations.Add(new PerceptionEvaluation {
                RuleId = PerceptionRuleIds.BackgroundTaskLost,
                RuleVersion = RuleVersion(PerceptionRuleIds.BackgroundTaskLost),
                SubjectKey = lost.Handle,
                Status = PerceptionConditionStatus.Met,
                ReasonCode = "handle-lost",
                Eligible = true,
                SuppressedReason = recommendationsEnabled ? string.Empty : "recommendations-disabled",
            });
            events.Add(new PerceptionEvent {
                EventId = $"background-lost:{lost.Handle}",
                Kind = PerceptionSourceKind.Background,
                Severity = PerceptionEventSeverity.MustDeliver,
                Text = $"后台进程已退出但登记仍在：{lost.Subject}（{lost.Handle}）。{lost.Detail}",
                Recommendation = BuildLostRecommendation(lost, recommendationsEnabled),
            });
        }
    }

    private static PerceptionRecommendation? BuildLostRecommendation(BackgroundLostHandle lost, bool recommendationsEnabled) =>
        recommendationsEnabled
            ? PerceptionCatalog.Default.BuildRecommendation(
                PerceptionRuleIds.BackgroundTaskLost,
                RecommendationId.From($"rec-bg-lost-{StableSignature([lost.Handle])}"),
                $"后台任务失联：{lost.Subject}（{lost.Handle}），{lost.Detail}。先主动查看状态与输出，再决定重启或继续。")
            : null;

    private static string RuleVersion(string ruleId) => PerceptionCatalog.Default.GetRule(ruleId).Version;

    private static string BuildActiveBody(IReadOnlyList<RunningHandle> running) {
        var listed = running
            .Take(4)
            .Select(static handle => $"{handle.Subject}（{handle.Handle}）")
            .ToList();
        var overflow = running.Count > listed.Count ? $" 等 {running.Count} 项" : string.Empty;
        var hints = running
            .Select(static handle => handle.InspectHint)
            .Where(static hint => !string.IsNullOrWhiteSpace(hint))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var hintText = hints.Count == 0 ? string.Empty : $"；主动查看入口：{string.Join("；", hints)}";
        return $"后台有 {running.Count} 项在跑：{string.Join("、", listed)}{overflow}。可主动查看、等候或继续当前工作{hintText}。";
    }

    /// <summary>把后台摘要句柄投影为统一感知句柄。</summary>
    private static PerceptionHandle ToHandle(RunningHandle handle) => new() {
        HandleId = HandleId.From(handle.Handle),
        Kind = PerceptionSourceKind.Background,
        Subject = handle.Subject,
        ElapsedText = handle.ElapsedText,
        ActiveElapsed = handle.ActiveElapsed,
        StartedAt = handle.StartedAt,
        SameTargetCount = handle.SameTargetCount,
        InspectHint = handle.InspectHint,
    };

    /// <summary>稳定短签名（FNV-1a 64 位）— 事件/推荐 ID 跨轮稳定且不暴露完整句柄列表。</summary>
    private static string StableSignature(IEnumerable<string> values) {
        var hash = 14695981039346656037UL;
        foreach (var value in values.OrderBy(static item => item, StringComparer.Ordinal)) {
            foreach (var ch in value) {
                hash ^= ch;
                hash *= 1099511628211UL;
            }
            hash ^= '|';
            hash *= 1099511628211UL;
        }
        return hash.ToString("x16");
    }
}