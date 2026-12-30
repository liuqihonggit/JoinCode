namespace Core.Query.Perception;

/// <summary>
/// 感知会话 — 单次查询内的有界收集、分级渲染与必达跟踪（ADR 0217 / DSG078）。
/// <para>
/// 关键约束：所有源并行收集且各有超时；任何源失败只降级为 Unknown，不得拖慢或中断 ReAct 循环；
/// 渲染采用“零内容零注入”，避免无变化时每轮增长 token。
/// 结构化推荐渲染为带选项卡片，接受 <c>PERCEPTION_DECISION:</c> 协议行回填决策与执行台账。
/// </para>
/// </summary>
public sealed class PerceptionSession : IPerceptionRuntime {
    /// <summary>注入文本的开头标记 — 持久化层据此识别并丢弃临时投影（ADR 0217）。</summary>
    public const string MessageOpenTag = PerceptionMessageTags.OpenTag;

    // 每次读取目录值，运行期覆盖即时生效，与 SituationPerceptionSource.EventBudget 保持同一口径。
    private static TimeSpan SourceTimeout => FeatureFlagCatalog.GetTimeSpan("PerceptionSession.SourceTimeoutMs");
    private static TimeSpan TotalBudget => FeatureFlagCatalog.GetTimeSpan("PerceptionSession.TotalBudgetMs");
    private static TimeSpan ReNotifyInterval => FeatureFlagCatalog.GetTimeSpan("PerceptionSession.ReNotifyActiveMs");
    private static TimeSpan WarningThreshold => FeatureFlagCatalog.GetTimeSpan("PerceptionSession.WarningActiveMs");
    private static int MaxHandles => FeatureFlagCatalog.GetInt("PerceptionSession.MaxHandles");
    private static int MaxEventChars => FeatureFlagCatalog.GetInt("PerceptionSession.MaxEventChars");

    private readonly IReadOnlyList<IPerceptionSource> _sources;
    private readonly PerceptionNoticeLedger _ledger = new();
    private readonly IPerceptionLedger? _perceptionLedger;
    private readonly SessionId _sessionId;
    private readonly QueryId _queryId;
    private readonly bool _recommendationProtocolEnabled;
    private readonly bool _experimentEnabled;
    private readonly Dictionary<string, DateTimeOffset> _eventRenderedAt = new(StringComparer.Ordinal);
    private readonly HashSet<string> _deliveredMustDeliver = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unavailableRendered = new(StringComparer.Ordinal);
    private readonly List<PerceptionEvent> _pendingMustDeliver = [];
    private readonly Dictionary<RecommendationId, RecommendationState> _recommendations = new();
    private readonly List<RecommendationId> _recommendationOrder = [];
    private readonly Dictionary<RecommendationId, ExecutionTracker> _executions = new();
    private readonly Dictionary<string, string> _lastEvaluations = new(StringComparer.Ordinal);
    private readonly HashSet<string> _sourceEvaluatedRules = new(StringComparer.Ordinal);
    private readonly HashSet<string> _experimentLogged = new(StringComparer.Ordinal);
    private int _evaluationSeq;
    private readonly bool _backgroundAlreadyInjected;
    private readonly Func<string, bool>? _markerPresent;
    private RecommendationId? _activeExecutionRecommendationId;
    private bool _flushedForEnd;
    private bool _recommendationsFinalized;

    /// <summary>
    /// 创建一次查询的感知会话。
    /// </summary>
    /// <param name="sources">感知源（可为空集合）。</param>
    /// <param name="backgroundAlreadyInjected">查询历史中是否已有轮首后台摘要 — 有则首轮不重复注入后台句柄。</param>
    /// <param name="markerPresent">压缩上下文标记探针；返回 true 表示该闹钟条件已被保留，不再泵送。</param>
    /// <param name="perceptionLedger">可选感知台账（DSG078）；为空表示不记录。</param>
    /// <param name="sessionId">会话 ID（台账关联键）。</param>
    /// <param name="queryId">查询 ID（台账关联键）。</param>
    /// <param name="recommendationProtocolEnabled">是否启用结构化推荐协议；为空时读取开关。</param>
    /// <param name="experimentEnabled">是否启用 A/B 实验分流；为空时读取开关。</param>
    public PerceptionSession(
        IEnumerable<IPerceptionSource> sources, bool backgroundAlreadyInjected,
        Func<string, bool>? markerPresent = null,
        IPerceptionLedger? perceptionLedger = null,
        SessionId? sessionId = null,
        QueryId? queryId = null,
        bool? recommendationProtocolEnabled = null,
        bool? experimentEnabled = null) {
        _sources = sources.ToList();
        _backgroundAlreadyInjected = backgroundAlreadyInjected;
        _markerPresent = markerPresent;
        _perceptionLedger = perceptionLedger;
        _sessionId = sessionId is { } sid && !sid.IsEmpty ? sid : SessionId.From("default");
        _queryId = queryId is null || queryId.IsEmpty ? QueryId.From(Guid.NewGuid().ToString("N")[..12]) : queryId;
        _recommendationProtocolEnabled = recommendationProtocolEnabled ?? JccFeatureFlags.PerceptionRecommendationsEnabled;
        _experimentEnabled = experimentEnabled ?? JccFeatureFlags.PerceptionExperimentsEnabled;
    }

    /// <summary>是否存在尚未送达的必达事件 — 收尾前必须复查。</summary>
    public bool HasPendingMustDeliver => _pendingMustDeliver.Count > 0;

    /// <summary>收尾前通知所有支持强制收尾的源，把未到期的一般/定时事件转为必达（DSG073）。</summary>
    public void FlushForEnd() {
        _flushedForEnd = true;
        foreach (var source in _sources) {
            if (source is IEndFlushPerceptionSource endFlush)
                endFlush.FlushForEnd();
        }
    }

    /// <summary>把一轮 LLM 输出转发给支持观察模型输出的源（DSG075 LLM 填写感知通道），并解析推荐决策行（DSG078）。</summary>
    /// <param name="content">本轮模型输出文本。</param>
    public void ObserveModelOutput(string? content) {
        foreach (var source in _sources) {
            if (source is not ILlmOutputPerceptionSource observer) continue;
            TryObserve(source, "观察模型输出", () => observer.ObserveModelOutput(content));
        }
        if (_recommendationProtocolEnabled) {
            foreach (var decision in PerceptionDecisionParser.Parse(content))
                HandleParsedDecision(decision);
        }
    }

    /// <summary>转发工具调用开始（DSG076 / ADR 0240）。</summary>
    /// <param name="toolName">工具名。</param>
    public void ObserveToolCallStarted(string toolName) {
        foreach (var source in _sources) {
            if (source is not IActionPerceptionSource observer) continue;
            TryObserve(source, "观察工具开始", () => observer.ObserveToolCallStarted(toolName));
        }
        if (_activeExecutionRecommendationId is { } recId && _executions.TryGetValue(recId, out var tracker)) {
            tracker.TotalCalls++;
            tracker.Tools.Add(toolName);
        }
    }

    /// <summary>转发工具调用完成（DSG076 / ADR 0240）。</summary>
    /// <param name="toolName">工具名。</param>
    /// <param name="succeeded">工具是否成功。</param>
    public void ObserveToolCallCompleted(string toolName, bool succeeded) {
        foreach (var source in _sources) {
            if (source is not IActionPerceptionSource observer) continue;
            TryObserve(source, "观察工具完成", () => observer.ObserveToolCallCompleted(toolName, succeeded));
        }
        if (_activeExecutionRecommendationId is { } recId && _executions.TryGetValue(recId, out var tracker) && !succeeded) {
            tracker.Failures++;
            tracker.FailedTools.Add(toolName);
        }
    }

    /// <summary>转发无工具调用的最终直接回复（DSG076 / ADR 0240）。</summary>
    public void ObserveDirectResponse() {
        foreach (var source in _sources) {
            if (source is not IActionPerceptionSource observer) continue;
            TryObserve(source, "观察直接回复", observer.ObserveDirectResponse);
        }
    }

    private static void TryObserve(IPerceptionSource source, string action, Action observe) {
        try {
            observe();
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLine($"[PERCEPTION] source={source.Name} {action}失败降级: {ex.Message}");
        }
    }

    /// <summary>
    /// 有界收集全部感知源 — 单源超时、总预算超时均降级为 Unknown，不抛出（查询取消除外）。
    /// </summary>
    /// <param name="cancellationToken">查询取消令牌。</param>
    /// <returns>合并快照。</returns>
    public async Task<PerceptionSnapshot> CollectAsync(CancellationToken cancellationToken = default) {
        if (_sources.Count == 0) {
            if (_flushedForEnd) FinalizeRecommendations();
            return new PerceptionSnapshot([], [], []);
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TotalBudget);
        var tasks = _sources
            .Select(source => CollectOneAsync(source, cancellationToken, budget.Token))
            .ToArray();

        try {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            Diag.WriteLine("[PERCEPTION] 总预算耗尽，未完成源按 Unknown 降级");
        }

        var handles = new List<PerceptionHandle>();
        var events = new List<PerceptionEvent>();
        var evaluations = new List<PerceptionEvaluation>();
        var unavailable = new List<string>();
        for (var i = 0; i < tasks.Length; i++) {
            if (!tasks[i].IsCompletedSuccessfully || tasks[i].Result.Result is not { } result) {
                unavailable.Add(_sources[i].Name);
                continue;
            }

            if (result.Unavailable) {
                unavailable.Add(_sources[i].Name);
                continue;
            }

            handles.AddRange(result.Handles);
            events.AddRange(result.Events);
            evaluations.AddRange(result.Evaluations);
        }

        ApplyExperiments(events);
        RecordEvaluations(evaluations);

        foreach (var pending in events.Where(evt => evt.Severity == PerceptionEventSeverity.MustDeliver)) {
            if (_deliveredMustDeliver.Contains(pending.EventId)) {
                continue;
            }

            if (_pendingMustDeliver.All(existing => existing.EventId != pending.EventId)) {
                _pendingMustDeliver.Add(pending);
            }
        }

        RegisterRecommendations(events);
        if (_flushedForEnd) FinalizeRecommendations();
        _ledger.RetainOnly(handles);
        return new PerceptionSnapshot(handles, events, unavailable);
    }

    /// <summary>
    /// 渲染并记账 — 返回空串表示本轮零注入。
    /// </summary>
    /// <param name="snapshot">本轮快照。</param>
    /// <param name="mustDeliverOnly">只渲染必达事件（收尾前复查用）。</param>
    /// <returns>形如 <c>&lt;perception&gt;…</c> 的注入文本；无内容时为空串。</returns>
    public string Consume(PerceptionSnapshot snapshot, bool mustDeliverOnly = false) {
        var now = DateTimeOffset.UtcNow;
        var pendingMustDeliver = _pendingMustDeliver.ToList();
        var events = mustDeliverOnly
            ? []
            : snapshot.Events
                .Where(evt => evt.Severity != PerceptionEventSeverity.MustDeliver && ShouldRenderEvent(evt, now))
                .ToList();
        var eligibleHandles = mustDeliverOnly
            ? []
            : snapshot.Handles
                .Where(handle => !_backgroundAlreadyInjected || !IsBackground(handle))
                .Where(handle => _ledger.ShouldRender(handle, ReNotifyInterval, WarningThreshold, now))
                .ToList();
        var handles = eligibleHandles.Take(MaxHandles).ToList();
        var unavailable = mustDeliverOnly
            ? []
            : snapshot.UnavailableSources.Where(name => _unavailableRendered.Add(name)).ToList();

        if (pendingMustDeliver.Count == 0 && events.Count == 0 && handles.Count == 0 && unavailable.Count == 0) {
            return string.Empty;
        }

        var builder = new StringBuilder();
        builder.AppendLine(MessageOpenTag);
        foreach (var evt in pendingMustDeliver) {
            AppendEventLine(builder, "[必达]", evt);
        }
        foreach (var evt in events.Where(evt => evt.Severity != PerceptionEventSeverity.MustDeliver)) {
            AppendEventLine(builder, $"[{EventLabel(evt.Severity)}]", evt);
        }
        foreach (var handle in handles) {
            builder.AppendLine(FormatHandle(handle));
        }
        if (eligibleHandles.Count > handles.Count) {
            builder.AppendLine($"…其余 {eligibleHandles.Count - handles.Count} 项运行中句柄省略");
        }
        foreach (var name in unavailable) {
            builder.AppendLine($"[降级] 感知源 {name} 本轮不可用（状态未知，不代表没有任务）");
        }
        builder.Append("</perception>");

        _ledger.Mark(handles, WarningThreshold, now);
        foreach (var evt in pendingMustDeliver) {
            _deliveredMustDeliver.Add(evt.EventId);
            _pendingMustDeliver.RemoveAll(existing => existing.EventId == evt.EventId);
        }
        foreach (var evt in events) {
            _eventRenderedAt[evt.EventId] = now;
        }
        return builder.ToString();
    }

    /// <summary>单源收集 — 超时/异常降级，查询取消向上抛。</summary>
    private static async Task<SourceOutcome> CollectOneAsync(
        IPerceptionSource source, CancellationToken queryToken, CancellationToken budgetToken) {
        try {
            var result = await source.CollectAsync(budgetToken)
                .WaitAsync(SourceTimeout, budgetToken)
                .ConfigureAwait(false);
            return new SourceOutcome(result);
        } catch (OperationCanceledException) when (!queryToken.IsCancellationRequested) {
            Diag.WriteLine($"[PERCEPTION] source={source.Name} 超时降级");
            return new SourceOutcome(null);
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION] source={source.Name} 失败降级: {ex.Message}");
            return new SourceOutcome(null);
        }
    }

    /// <summary>事件是否应在本轮渲染 — MustNotify 按间隔重复，Advisory 只出现一次。</summary>
    private bool ShouldRenderEvent(PerceptionEvent evt, DateTimeOffset now) {
        if (evt.Severity == PerceptionEventSeverity.MustDeliver) {
            return true;
        }

        // 结构化推荐已投递过一次就不再按间隔重复刷屏（决策已记录或等待收尾记 NoDecision）。
        if (evt.Recommendation is { } rec && _recommendations.TryGetValue(rec.RecommendationId, out var recState) && recState.Delivered)
            return false;

        // 压缩摘要中仍有标记 = 条件已被保住，不再消耗 token 重复泵送。
        if (_markerPresent?.Invoke(MarkerToken(evt)) == true) {
            return false;
        }

        if (!_eventRenderedAt.TryGetValue(evt.EventId, out var lastRendered)) {
            return true;
        }

        return evt.Severity == PerceptionEventSeverity.MustNotify && now - lastRendered >= ReNotifyInterval;
    }

    private void AppendEventLine(StringBuilder builder, string prefix, PerceptionEvent evt) {
        if (evt.Recommendation is not { } rec) {
            builder.AppendLine($"{prefix} {Truncate(evt.Text)} <!-- {MarkerToken(evt)} -->");
            return;
        }

        if (!_recommendationProtocolEnabled) {
            builder.AppendLine($"{prefix} {Truncate(evt.Text)} <!-- {MarkerToken(evt)} -->");
            return;
        }

        var body = string.IsNullOrWhiteSpace(rec.Body) ? evt.Text : rec.Body;
        if (!string.IsNullOrWhiteSpace(rec.Title)) body = $"{rec.Title}｜{body}";
        builder.AppendLine($"{prefix} {Truncate(body)} <!-- {MarkerToken(evt)} -->");
        builder.AppendLine($"  推荐ID: {rec.RecommendationId}；规则: {rec.RuleId}@{rec.RuleVersion}");
        if (rec.Options.Count > 0) {
            var options = string.Join("；", rec.Options.Select(static option =>
                $"{option.OptionId}={option.Label}{(option.Risk == PerceptionOptionRisk.ReadOnly ? "（只读）" : option.Risk == PerceptionOptionRisk.Mutating ? "（中风险）" : "（高风险）")}"));
            builder.AppendLine($"  可选项: {options}");
        }
        if (rec.AllowIgnore) builder.AppendLine("  也可选择 ignore=忽略或 decline=拒绝");
        if (rec.RequireDecision) {
            builder.AppendLine($"  如采纳，请在回复末尾单独一行: PERCEPTION_DECISION: rec={rec.RecommendationId}; choice=<选项ID|ignore|decline>; note=<可选>");
        }
        MarkRecommendationDelivered(evt, rec);
    }

    private void ApplyExperiments(List<PerceptionEvent> events) {
        if (!_experimentEnabled) return;
        for (var i = 0; i < events.Count; i++) {
            var evt = events[i];
            if (evt.Recommendation is not { } rec) continue;
            var experiment = PerceptionCatalog.Default.FindExperimentForRule(rec.RuleId);
            if (experiment is null) continue;
            var variant = PerceptionExperimentAssigner.Assign(experiment, _sessionId);
            events[i] = evt with { Recommendation = PerceptionExperimentAssigner.Apply(rec, experiment, variant) };
            if (!_experimentLogged.Add($"{experiment.Id}:{variant.Id}")) continue;
            AppendLedger(new PerceptionLedgerEntry {
                Type = PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Assignment),
                SessionId = _sessionId,
                QueryId = _queryId,
                RuleId = experiment.RuleId,
                RuleVersion = experiment.Version,
                Status = "assigned",
                ReasonCode = "session-hash",
                ExperimentId = ExperimentId.From(experiment.Id),
                Variant = variant.Id,
                Detail = $"weight={variant.Weight}",
            });
        }
    }

    private void RecordEvaluations(IReadOnlyList<PerceptionEvaluation> evaluations) {
        foreach (var evaluation in evaluations) {
            _sourceEvaluatedRules.Add(evaluation.RuleId);
            var key = $"{evaluation.RuleId}|{evaluation.SubjectKey}";
            var fingerprint = $"{evaluation.Status}|{evaluation.Eligible}|{evaluation.ReasonCode}|{evaluation.SuppressedReason}";
            if (_lastEvaluations.TryGetValue(key, out var previous) && previous == fingerprint) continue;
            _lastEvaluations[key] = fingerprint;
            var status = evaluation.Status switch {
                PerceptionConditionStatus.Met => "met",
                PerceptionConditionStatus.NotMet => "not-met",
                _ => "unknown",
            };
            AppendLedger(new PerceptionLedgerEntry {
                Type = PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Evaluation),
                SessionId = _sessionId,
                QueryId = _queryId,
                EvaluationId = EvaluationId.From($"eval:{evaluation.RuleId}:{++_evaluationSeq}"),
                RuleId = evaluation.RuleId,
                RuleVersion = evaluation.RuleVersion,
                SubjectKey = evaluation.SubjectKey,
                Status = status,
                ReasonCode = evaluation.ReasonCode,
                Eligible = evaluation.Eligible,
                Detail = evaluation.SuppressedReason,
            });
        }
    }

    private void RegisterRecommendations(IReadOnlyList<PerceptionEvent> events) {
        foreach (var evt in events) {
            if (evt.Recommendation is not { } rec) continue;
            if (!_recommendations.TryAdd(rec.RecommendationId, new RecommendationState(rec, evt))) continue;
            _recommendationOrder.Add(rec.RecommendationId);
            if (_sourceEvaluatedRules.Contains(rec.RuleId)) continue;
            AppendLedger(new PerceptionLedgerEntry {
                Type = PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Evaluation),
                SessionId = _sessionId,
                QueryId = _queryId,
                EvaluationId = EvaluationId.From($"eval:{rec.RecommendationId}"),
                RecommendationId = rec.RecommendationId,
                RuleId = rec.RuleId,
                RuleVersion = rec.RuleVersion,
                SubjectKey = evt.EventId,
                Status = "met",
                ReasonCode = "recommendation-emitted",
                Eligible = true,
                ExperimentId = rec.ExperimentId ?? ExperimentId.Empty,
                Variant = rec.ExperimentVariant ?? string.Empty,
                Detail = $"severity={evt.Severity}",
            });
        }
    }

    private void MarkRecommendationDelivered(PerceptionEvent evt, PerceptionRecommendation rec) {
        if (!_recommendations.TryGetValue(rec.RecommendationId, out var state) || state.Delivered) return;
        state.Delivered = true;
        AppendLedger(new PerceptionLedgerEntry {
            Type = PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Delivered),
            SessionId = _sessionId,
            QueryId = _queryId,
            RecommendationId = rec.RecommendationId,
            RuleId = rec.RuleId,
            RuleVersion = rec.RuleVersion,
            SubjectKey = evt.EventId,
            Status = "delivered",
            ReasonCode = "rendered",
            Delivered = true,
            ExperimentId = rec.ExperimentId ?? ExperimentId.Empty,
            Variant = rec.ExperimentVariant ?? string.Empty,
            Detail = string.Join(",", rec.Options.Select(static option => option.OptionId.Value)),
        });
        if (rec.ExperimentId is { IsEmpty: false }) {
            AppendLedger(new PerceptionLedgerEntry {
                Type = PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Exposure),
                SessionId = _sessionId,
                QueryId = _queryId,
                RecommendationId = rec.RecommendationId,
                RuleId = rec.RuleId,
                RuleVersion = rec.RuleVersion,
                Status = "exposed",
                ReasonCode = "rendered",
                Delivered = true,
                ExperimentId = rec.ExperimentId ?? ExperimentId.Empty,
                Variant = rec.ExperimentVariant ?? string.Empty,
            });
        }
    }

    private void HandleParsedDecision(ParsedPerceptionDecision parsed) {
        if (!parsed.WellFormed) {
            AppendDecisionLedger(parsed.RecommendationId, PerceptionDecisionKind.Invalid, OptionId.Empty,
                parsed.Choice, parsed.Error, parsed.RawLine);
            return;
        }
        if (!_recommendations.TryGetValue(parsed.RecommendationId, out var state)) {
            AppendDecisionLedger(parsed.RecommendationId, PerceptionDecisionKind.Invalid, OptionId.Empty,
                parsed.Choice, "unknown-recommendation", parsed.RawLine);
            return;
        }
        if (state.Decision is not null) {
            AppendDecisionLedger(parsed.RecommendationId, PerceptionDecisionKind.Invalid, OptionId.Empty,
                parsed.Choice, "duplicate-decision", parsed.RawLine);
            return;
        }

        var rec = state.Recommendation;
        var choice = parsed.Choice.Trim();
        PerceptionDecisionKind kind;
        var optionId = OptionId.Empty;
        var reason = string.Empty;
        if (choice.Equals("ignore", StringComparison.OrdinalIgnoreCase)
            || choice.Equals("ignored", StringComparison.OrdinalIgnoreCase)) {
            kind = PerceptionDecisionKind.Ignored;
            if (!rec.AllowIgnore) {
                kind = PerceptionDecisionKind.Invalid;
                reason = "ignore-not-allowed";
            }
        } else if (choice.Equals("decline", StringComparison.OrdinalIgnoreCase)
            || choice.Equals("declined", StringComparison.OrdinalIgnoreCase)) {
            kind = PerceptionDecisionKind.Declined;
        } else {
            var option = rec.Options.FirstOrDefault(item =>
                string.Equals(item.OptionId.Value, choice, StringComparison.OrdinalIgnoreCase));
            if (option is null) {
                kind = PerceptionDecisionKind.Invalid;
                reason = "invalid-option";
            } else {
                kind = PerceptionDecisionKind.Chosen;
                optionId = option.OptionId;
            }
        }

        if (kind == PerceptionDecisionKind.Invalid) {
            AppendDecisionLedger(parsed.RecommendationId, kind, OptionId.Empty, parsed.Choice, reason, parsed.RawLine);
            return;
        }

        state.Decision = kind;
        state.OptionId = optionId;
        state.RawChoice = Clip(parsed.Choice, 120);
        state.DecisionAt = DateTimeOffset.UtcNow;
        AppendDecisionLedger(parsed.RecommendationId, kind, optionId, parsed.Choice, "protocol-decision", parsed.RawLine);
        if (kind == PerceptionDecisionKind.Chosen) {
            _activeExecutionRecommendationId = parsed.RecommendationId;
            _executions[parsed.RecommendationId] = new ExecutionTracker();
        }
        Diag.WriteLine($"[PERCEPTION-DECISION] rec={parsed.RecommendationId} kind={PerceptionLedgerWire.DecisionStatus(kind)} option={optionId} rule={rec.RuleId}");
    }

    private void AppendDecisionLedger(
        RecommendationId recommendationId, PerceptionDecisionKind kind, OptionId optionId, string rawChoice, string reasonCode, string detail) {
        var state = _recommendations.GetValueOrDefault(recommendationId);
        AppendLedger(new PerceptionLedgerEntry {
            Type = PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Decision),
            SessionId = _sessionId,
            QueryId = _queryId,
            RecommendationId = recommendationId,
            RuleId = state?.Recommendation.RuleId ?? string.Empty,
            RuleVersion = state?.Recommendation.RuleVersion ?? "1",
            Status = PerceptionLedgerWire.DecisionStatus(kind),
            ReasonCode = reasonCode,
            OptionId = optionId,
            RawChoice = Clip(rawChoice, 120),
            ExperimentId = state?.Recommendation.ExperimentId ?? ExperimentId.Empty,
            Variant = state?.Recommendation.ExperimentVariant ?? string.Empty,
            Detail = Clip(detail, 160),
        });
    }

    private void FinalizeRecommendations() {
        if (_recommendationsFinalized) return;
        _recommendationsFinalized = true;
        foreach (var recId in _recommendationOrder) {
            if (!_recommendations.TryGetValue(recId, out var state)) continue;
            var rec = state.Recommendation;
            if (state.Decision is null) {
                state.Decision = PerceptionDecisionKind.NoDecision;
                AppendDecisionLedger(recId, PerceptionDecisionKind.NoDecision, OptionId.Empty, string.Empty,
                    rec.RequireDecision ? "model-did-not-decide" : "decision-not-required", "finalize");
            }
            if (!state.Delivered) {
                AppendLedger(new PerceptionLedgerEntry {
                    Type = PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Delivered),
                    SessionId = _sessionId,
                    QueryId = _queryId,
                    RecommendationId = recId,
                    RuleId = rec.RuleId,
                    RuleVersion = rec.RuleVersion,
                    Status = "suppressed",
                    ReasonCode = "not-rendered",
                    Delivered = false,
                    ExperimentId = rec.ExperimentId ?? ExperimentId.Empty,
                    Variant = rec.ExperimentVariant ?? string.Empty,
                });
                if (rec.ExperimentId is { IsEmpty: false }) {
                    AppendLedger(new PerceptionLedgerEntry {
                        Type = PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Exposure),
                        SessionId = _sessionId,
                        QueryId = _queryId,
                        RecommendationId = recId,
                        RuleId = rec.RuleId,
                        RuleVersion = rec.RuleVersion,
                        Status = "suppressed",
                        ReasonCode = "not-rendered",
                        Delivered = false,
                        ExperimentId = rec.ExperimentId ?? ExperimentId.Empty,
                        Variant = rec.ExperimentVariant ?? string.Empty,
                    });
                }
            }

            FinalizeExecution(recId, state, rec);
        }
    }

    private void FinalizeExecution(RecommendationId recId, RecommendationState state, PerceptionRecommendation rec) {
        if (state.Decision == PerceptionDecisionKind.Chosen) {
            _executions.TryGetValue(recId, out var tracker);
            var calls = tracker?.TotalCalls ?? 0;
            var failures = tracker?.Failures ?? 0;
            var status = calls == 0 ? "not-observed" : failures > 0 ? "failed" : "succeeded";
            var tools = tracker is null ? string.Empty : string.Join(",", tracker.Tools);
            var detail = calls == 0
                ? "no-tool-call-observed"
                : $"calls={calls};failures={failures};tools={Clip(tools, 80)}";
            AppendLedger(new PerceptionLedgerEntry {
                Type = PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Execution),
                SessionId = _sessionId,
                QueryId = _queryId,
                RecommendationId = recId,
                RuleId = rec.RuleId,
                RuleVersion = rec.RuleVersion,
                Status = status,
                ReasonCode = calls == 0 ? "not-observed" : failures > 0 ? "tool-failed" : "observed",
                OptionId = state.OptionId,
                ExperimentId = rec.ExperimentId ?? ExperimentId.Empty,
                Variant = rec.ExperimentVariant ?? string.Empty,
                Detail = detail,
            });
            return;
        }

        AppendLedger(new PerceptionLedgerEntry {
            Type = PerceptionLedgerWire.EventType(PerceptionLedgerEventType.Execution),
            SessionId = _sessionId,
            QueryId = _queryId,
            RecommendationId = recId,
            RuleId = rec.RuleId,
            RuleVersion = rec.RuleVersion,
            Status = "not-executed",
            ReasonCode = PerceptionLedgerWire.DecisionStatus(state.Decision ?? PerceptionDecisionKind.NoDecision),
            OptionId = state.OptionId,
            ExperimentId = rec.ExperimentId ?? ExperimentId.Empty,
            Variant = rec.ExperimentVariant ?? string.Empty,
        });
    }

    private void AppendLedger(PerceptionLedgerEntry entry) {
        if (_perceptionLedger is null) return;
        try {
            _perceptionLedger.Append(entry);
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-LEDGER] record failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>渲染事件时写入的稳定标记 — 压缩提示词应把它抄进“其他”字段。</summary>
    private static string MarkerToken(PerceptionEvent evt) =>
        $"jcc-alarm:{evt.Marker ?? evt.EventId}";

    /// <summary>句柄是否属于后台来源。</summary>
    private static bool IsBackground(PerceptionHandle handle) =>
        handle.Kind is PerceptionSourceKind.Background or PerceptionSourceKind.Remote;

    /// <summary>格式化一条运行中句柄。</summary>
    private static string FormatHandle(PerceptionHandle handle) {
        var duplicate = handle.SameTargetCount > 1 ? $"，同目标 {handle.SameTargetCount} 路" : string.Empty;
        var inspect = string.IsNullOrWhiteSpace(handle.InspectHint) ? string.Empty : $"，查看：{handle.InspectHint}";
        return $"- [{KindLabel(handle.Kind)}] {handle.Subject}：{handle.HandleId}（{handle.ElapsedText}{duplicate}{inspect}）";
    }

    /// <summary>来源短标签。</summary>
    private static string KindLabel(PerceptionSourceKind kind) => kind switch {
        PerceptionSourceKind.Background => "后台",
        PerceptionSourceKind.Remote => "远程",
        PerceptionSourceKind.Hook => "钩子",
        PerceptionSourceKind.System => "系统",
        _ => "通知",
    };

    /// <summary>优先级短标签。</summary>
    private static string EventLabel(PerceptionEventSeverity severity) => severity switch {
        PerceptionEventSeverity.MustDeliver => "必达",
        PerceptionEventSeverity.MustNotify => "提示",
        _ => "观察",
    };

    /// <summary>单条文本截断 — 防止长输出撑爆注入。</summary>
    private static string Truncate(string text) {
        var normalized = (text ?? string.Empty).ReplaceLineEndings(" ").Trim();
        var max = Math.Max(40, MaxEventChars);
        return normalized.Length <= max
            ? normalized
            : string.Concat(normalized.AsSpan(0, max - 1), "…");
    }

    private static string Clip(string text, int max) =>
        string.IsNullOrEmpty(text) || text.Length <= max ? text : text[..(max - 1)] + "…";

    /// <summary>单源结果包装 — null 表示不可用。</summary>
    private readonly record struct SourceOutcome(PerceptionSourceResult? Result);

    /// <summary>单条推荐在本次查询内的状态（决策/投递/执行观察）。</summary>
    private sealed class RecommendationState(PerceptionRecommendation recommendation, PerceptionEvent evt) {
        /// <summary>推荐内容。</summary>
        public PerceptionRecommendation Recommendation { get; } = recommendation;

        /// <summary>来源事件。</summary>
        public PerceptionEvent Event { get; } = evt;

        /// <summary>是否已渲染投递。</summary>
        public bool Delivered { get; set; }

        /// <summary>模型决策归类。</summary>
        public PerceptionDecisionKind? Decision { get; set; }

        /// <summary>选中的选项 ID。</summary>
        public OptionId OptionId { get; set; } = OptionId.Empty;

        /// <summary>模型原始选择文本。</summary>
        public string RawChoice { get; set; } = string.Empty;

        /// <summary>决策时间。</summary>
        public DateTimeOffset? DecisionAt { get; set; }
    }

    /// <summary>单条已选推荐的工具调用观察。</summary>
    private sealed class ExecutionTracker {
        /// <summary>观察到的工具调用次数。</summary>
        public int TotalCalls { get; set; }

        /// <summary>失败工具调用次数。</summary>
        public int Failures { get; set; }

        /// <summary>观察到的工具名列表。</summary>
        public List<string> Tools { get; } = [];

        /// <summary>失败工具名列表。</summary>
        public List<string> FailedTools { get; } = [];
    }
}