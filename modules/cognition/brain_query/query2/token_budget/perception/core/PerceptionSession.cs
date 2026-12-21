namespace Core.Query.Perception;

/// <summary>
/// 感知会话 — 单次查询内的有界收集、分级渲染与必达跟踪（ADR 0217）。
/// <para>
/// 关键约束：所有源并行收集且各有超时；任何源失败只降级为 Unknown，不得拖慢或中断 ReAct 循环；
/// 渲染采用“零内容零注入”，避免无变化时每轮增长 token。
/// </para>
/// </summary>
public sealed class PerceptionSession {
    /// <summary>注入文本的开头标记 — 持久化层据此识别并丢弃临时投影（ADR 0217）。</summary>
    public const string MessageOpenTag = PerceptionMessageTags.OpenTag;

    private static readonly TimeSpan SourceTimeout = FeatureFlagCatalog.GetTimeSpan("PerceptionSession.SourceTimeoutMs");
    private static readonly TimeSpan TotalBudget = FeatureFlagCatalog.GetTimeSpan("PerceptionSession.TotalBudgetMs");
    private static readonly TimeSpan ReNotifyInterval = FeatureFlagCatalog.GetTimeSpan("PerceptionSession.ReNotifyActiveMs");
    private static readonly TimeSpan WarningThreshold = FeatureFlagCatalog.GetTimeSpan("PerceptionSession.WarningActiveMs");
    private static readonly int MaxHandles = FeatureFlagCatalog.GetInt("PerceptionSession.MaxHandles");
    private static readonly int MaxEventChars = FeatureFlagCatalog.GetInt("PerceptionSession.MaxEventChars");

    private readonly IReadOnlyList<IPerceptionSource> _sources;
    private readonly PerceptionNoticeLedger _ledger = new();
    private readonly Dictionary<string, DateTimeOffset> _eventRenderedAt = new(StringComparer.Ordinal);
    private readonly HashSet<string> _deliveredMustDeliver = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unavailableRendered = new(StringComparer.Ordinal);
    private readonly List<PerceptionEvent> _pendingMustDeliver = [];
    private readonly bool _backgroundAlreadyInjected;
    private readonly Func<string, bool>? _markerPresent;

    /// <summary>
    /// 创建一次查询的感知会话。
    /// </summary>
    /// <param name="sources">感知源（可为空集合）。</param>
    /// <param name="backgroundAlreadyInjected">查询历史中是否已有轮首后台摘要 — 有则首轮不重复注入后台句柄。</param>
    /// <param name="markerPresent">压缩上下文标记探针；返回 true 表示该闹钟条件已被保留，不再泵送。</param>
    public PerceptionSession(
        IEnumerable<IPerceptionSource> sources, bool backgroundAlreadyInjected,
        Func<string, bool>? markerPresent = null) {
        _sources = sources.ToList();
        _backgroundAlreadyInjected = backgroundAlreadyInjected;
        _markerPresent = markerPresent;
    }

    /// <summary>是否存在尚未送达的必达事件 — 收尾前必须复查。</summary>
    public bool HasPendingMustDeliver => _pendingMustDeliver.Count > 0;

    /// <summary>收尾前通知所有支持强制收尾的源，把未到期的一般/定时事件转为必达（DSG073）。</summary>
    public void FlushForEnd() {
        foreach (var source in _sources) {
            if (source is IEndFlushPerceptionSource endFlush)
                endFlush.FlushForEnd();
        }
    }

    /// <summary>把一轮 LLM 输出转发给支持观察模型输出的源（DSG075 LLM 填写感知通道）。</summary>
    /// <param name="content">本轮模型输出文本。</param>
    public void ObserveModelOutput(string? content) {
        foreach (var source in _sources) {
            if (source is not ILlmOutputPerceptionSource observer) continue;
            TryObserve(source, "观察模型输出", () => observer.ObserveModelOutput(content));
        }
    }

    /// <summary>转发工具调用开始（DSG076 / ADR 0240）。</summary>
    /// <param name="toolName">工具名。</param>
    public void ObserveToolCallStarted(string toolName) {
        foreach (var source in _sources) {
            if (source is not IActionPerceptionSource observer) continue;
            TryObserve(source, "观察工具开始", () => observer.ObserveToolCallStarted(toolName));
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
        }

        foreach (var pending in events.Where(evt => evt.Severity == PerceptionEventSeverity.MustDeliver)) {
            if (_deliveredMustDeliver.Contains(pending.EventId)) {
                continue;
            }

            if (_pendingMustDeliver.All(existing => existing.EventId != pending.EventId)) {
                _pendingMustDeliver.Add(pending);
            }
        }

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
            builder.AppendLine($"[必达] {Truncate(evt.Text)} <!-- {MarkerToken(evt)} -->");
        }
        foreach (var evt in events.Where(evt => evt.Severity != PerceptionEventSeverity.MustDeliver)) {
            builder.AppendLine($"[{EventLabel(evt.Severity)}] {Truncate(evt.Text)} <!-- {MarkerToken(evt)} -->");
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

        // 压缩摘要中仍有标记 = 条件已被保住，不再消耗 token 重复泵送。
        if (_markerPresent?.Invoke(MarkerToken(evt)) == true) {
            return false;
        }

        if (!_eventRenderedAt.TryGetValue(evt.EventId, out var lastRendered)) {
            return true;
        }

        return evt.Severity == PerceptionEventSeverity.MustNotify && now - lastRendered >= ReNotifyInterval;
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
        return $"- [{KindLabel(handle.Kind)}] {handle.Subject}：{handle.HandleId}（{handle.ElapsedText}{duplicate}）";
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
        return normalized.Length <= MaxEventChars
            ? normalized
            : string.Concat(normalized.AsSpan(0, MaxEventChars - 1), "…");
    }

    /// <summary>单源结果包装 — null 表示不可用。</summary>
    private readonly record struct SourceOutcome(PerceptionSourceResult? Result);
}