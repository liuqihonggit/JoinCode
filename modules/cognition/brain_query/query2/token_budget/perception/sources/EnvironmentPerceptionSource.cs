namespace Core.Query.Perception;

/// <summary>
/// 运行时环境感知源（DSG073）— 系统级感知能力：0 轮冲突引导、按 YAML 分类/等级投递环境事件、收尾前强制 flush。
/// <para>每个查询各自持有实例：以创建时事件日志末尾为基线，不重放历史旧事件、不与其他 bot/子代理抢游标；
/// 不唤醒空闲会话，只在本查询的迭代步进点收集。</para>
/// </summary>
public sealed class EnvironmentPerceptionSource : IPerceptionSource, IEndFlushPerceptionSource {
    private readonly EnvironmentEventLog _log;
    private readonly RuntimeEventRules _rules;
    private readonly IReadOnlyList<EnvironmentConflict> _initialConflicts;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<long> _todoGeneration;
    private static readonly int MaxSeenIds = RuntimeEventSettings.MaxSeenEventIds;
    private readonly List<PendingEvent> _normalPending = [];
    private readonly List<PendingEvent> _timerPending = [];
    private readonly HashSet<string> _seenIds = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();
    private long _offset;
    private string _generation = string.Empty;
    private string? _lastEventId;
    private bool _firstCollect = true;
    private bool _forceFlush;
    private DateTimeOffset _lastNormalAt;
    private DateTimeOffset _lastTimerAt;
    private long _lastTodoGeneration;

    /// <summary>创建本次查询的环境感知源（测试可注入冲突、时钟与 TODO 代数）。</summary>
    public EnvironmentPerceptionSource(
        EnvironmentEventLog log,
        RuntimeEventRules rules,
        IReadOnlyList<EnvironmentConflict>? initialConflicts = null,
        Func<DateTimeOffset>? clock = null,
        Func<long>? todoGeneration = null) {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _initialConflicts = initialConflicts ?? [];
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _todoGeneration = todoGeneration ?? (() => EnvironmentPerceptionSignals.TodoGeneration);
        _offset = SafeOffset();
        _generation = _log.ReadGeneration();
        _lastEventId = _log.TryGetCurrentLastEventId(out var baselineEventId) ? baselineEventId : null;
        var now = _clock();
        _lastNormalAt = now;
        _lastTimerAt = now;
        _lastTodoGeneration = _todoGeneration();
    }

    /// <inheritdoc />
    public string Name => "environment";

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.System;

    /// <inheritdoc />
    public void FlushForEnd() => _forceFlush = true;

    /// <inheritdoc />
    public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        try {
            var now = _clock();
            var events = new List<PerceptionEvent>();
            if (_firstCollect) {
                _firstCollect = false;
                AddBootstrap(events);
            }
            PollNewEvents(events);
            var todoGen = _todoGeneration();
            if (_forceFlush) {
                _forceFlush = false;
                FlushPendingAsMustDeliver(events);
                _lastTodoGeneration = todoGen;
                return Task.FromResult(new PerceptionSourceResult { Events = events });
            }
            DeliverDue(_normalPending, ref _lastNormalAt, now, _lastTodoGeneration, todoGen, events);
            DeliverDue(_timerPending, ref _lastTimerAt, now, 0, 0, events);
            _lastTodoGeneration = todoGen;
            return Task.FromResult(new PerceptionSourceResult { Events = events });
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-ENV] collect failed: {ex.GetType().Name}: {ex.Message}");
            return Task.FromResult(PerceptionSourceResult.UnavailableResult);
        }
    }

    private void PollNewEvents(List<PerceptionEvent> events) {
        var generation = _log.ReadGeneration();
        var rotated = !string.Equals(generation, _generation, StringComparison.Ordinal);
        _generation = generation;
        var fresh = _log.ReadSince(rotated ? 0 : _offset, out var nextOffset);
        // 文件被压缩/重写导致偏移失效：跳过保留窗口里已消费/基线之前的旧事件（定位到锚点事件为止）
        var skipUntilAnchor = (rotated || nextOffset < _offset) && !string.IsNullOrEmpty(_lastEventId);
        var skipped = new List<EnvironmentEvent>();
        foreach (var evt in fresh) {
            if (skipUntilAnchor) {
                skipped.Add(evt);
                if (string.Equals(evt.Id, _lastEventId, StringComparison.Ordinal))
                    skipUntilAnchor = false;
                continue;
            }
            ProcessNewEvent(evt, events);
        }
        if (skipUntilAnchor) {
            // 锚点已被压缩裁掉：保留窗口整体位于锚点之后，按已见集合去重后正常处理
            foreach (var evt in skipped)
                ProcessNewEvent(evt, events);
        }
        _offset = nextOffset;
    }

    private void ProcessNewEvent(EnvironmentEvent evt, List<PerceptionEvent> events) {
        if (!IsNewEvent(evt)) return;
        if (!string.IsNullOrEmpty(evt.Id)) _lastEventId = evt.Id;
        var rule = _rules.Resolve(evt.Kind);
        if (!rule.Hint || !_rules.IsEnabled(rule)) return;
        var level = _rules.ResolveDelivery(rule);
        var pending = new PendingEvent(evt, rule, level);
        switch (level.Cadence) {
            case RuntimeDeliveryCadence.EveryStep:
                events.Add(ToPerception(pending, PerceptionEventSeverity.MustDeliver));
                break;
            case RuntimeDeliveryCadence.TodoRoundOrInterval:
                _normalPending.Add(pending);
                break;
            case RuntimeDeliveryCadence.Timer:
                _timerPending.Add(pending);
                break;
        }
    }

    private bool IsNewEvent(EnvironmentEvent evt) {
        if (string.IsNullOrEmpty(evt.Id)) return true;
        if (!_seenIds.Add(evt.Id)) return false;
        _seenOrder.Enqueue(evt.Id);
        while (_seenOrder.Count > MaxSeenIds)
            _seenIds.Remove(_seenOrder.Dequeue());
        return true;
    }

    private void DeliverDue(
        List<PendingEvent> pending, ref DateTimeOffset lastAt, DateTimeOffset now,
        long lastTodoGen, long currentTodoGen, List<PerceptionEvent> events) {
        if (pending.Count == 0) return;
        var interval = TimeSpan.FromSeconds(Math.Max(0, pending[0].Level.IntervalSeconds));
        var due = now - lastAt >= interval || (currentTodoGen != lastTodoGen);
        if (!due) return;
        foreach (var item in pending)
            events.Add(ToPerception(item, PerceptionEventSeverity.MustNotify));
        pending.Clear();
        lastAt = now;
    }

    private void FlushPendingAsMustDeliver(List<PerceptionEvent> events) {
        foreach (var item in _normalPending.Concat(_timerPending)) {
            if (item.Level.FlushOnEnd)
                events.Add(ToPerception(item, PerceptionEventSeverity.MustDeliver));
        }
        _normalPending.Clear();
        _timerPending.Clear();
    }

    private void AddBootstrap(List<PerceptionEvent> events) {
        if (_initialConflicts.Count == 0) return;
        var rule = _rules.Resolve("git_worktree_overlap");
        if (!rule.Bootstrap || !rule.Hint || !_rules.IsEnabled(rule)) return;
        // 卡片按全局单事件预算自适应截断（默认 MaxEventChars=240），不再为一张卡片抬高全局上限
        var budget = Math.Clamp(FeatureFlagCatalog.GetInt("PerceptionSession.MaxEventChars") - 16, 120, 560);
        var xml = EnvironmentConflictFormatter.FormatBootstrap(_initialConflicts, budget);
        if (xml.Length == 0) return;
        var signature = $"{_initialConflicts[0].CurrentBranch}|{_initialConflicts[0].OtherLabel}|{string.Join(",", _initialConflicts[0].Paths)}";
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(signature))).ToLowerInvariant()[..12];
        events.Add(new PerceptionEvent {
            EventId = $"env-bootstrap:{hash}",
            Kind = PerceptionSourceKind.System,
            Severity = PerceptionEventSeverity.MustNotify,
            Text = xml,
            CapturedAt = _clock(),
        });
    }

    private PerceptionEvent ToPerception(PendingEvent item, PerceptionEventSeverity severity) {
        var evt = item.Event;
        var summary = string.IsNullOrWhiteSpace(evt.Summary)
            ? (string.IsNullOrWhiteSpace(evt.NewValue) ? evt.Kind : evt.NewValue)
            : evt.Summary;
        var content = summary;
        if (evt.Paths.Count > 0) content += "；涉及: " + string.Join(", ", evt.Paths.Take(4));
        var maxChars = Math.Max(60, RuntimeEventSettings.HintMaxChars);
        if (content.Length > maxChars) content = content[..(maxChars - 1)] + "…";
        var escapedKind = Escape(evt.Kind);
        var escapedContent = Escape(content);
        var text = $"[{item.Level.Label}] <environment_hint kind=\"{escapedKind}\" level=\"{Escape(item.Level.Name)}\" ignorable=\"true\">{escapedContent}</environment_hint>";
        return new PerceptionEvent {
            EventId = $"env-evt:{evt.Id}",
            Kind = PerceptionSourceKind.System,
            Severity = severity,
            Text = text,
            CapturedAt = _clock(),
        };
    }

    private long SafeOffset() {
        try {
            return _log.CurrentByteLength();
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-ENV] read baseline failed: {ex.Message}");
            return 0;
        }
    }

    private static string Escape(string text) =>
        System.Security.SecurityElement.Escape(text) ?? string.Empty;

    private sealed record PendingEvent(EnvironmentEvent Event, RuntimeEventRule Rule, RuntimeEventDeliveryLevel Level);
}