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
    private readonly List<PendingEvent> _normalPending = [];
    private readonly List<PendingEvent> _timerPending = [];
    private int _cursor;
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
        _cursor = SafeEventCount();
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
            PollNewEvents(now, events);
            if (_forceFlush) {
                _forceFlush = false;
                FlushPendingAsMustDeliver(events);
                return Task.FromResult(new PerceptionSourceResult { Events = events });
            }
            DeliverDue(_normalPending, NowInterval("normal", 600), ref _lastNormalAt, now, _lastTodoGeneration,
                _todoGeneration(), events);
            DeliverDue(_timerPending, NowInterval("timer", 300), ref _lastTimerAt, now, 0, 0, events);
            _lastTodoGeneration = _todoGeneration();
            return Task.FromResult(new PerceptionSourceResult { Events = events });
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-ENV] collect failed: {ex.GetType().Name}: {ex.Message}");
            return Task.FromResult(PerceptionSourceResult.UnavailableResult);
        }
    }

    private void PollNewEvents(DateTimeOffset now, List<PerceptionEvent> events) {
        var all = _log.ReadAllEvents();
        if (_cursor > all.Count) _cursor = all.Count;
        for (var i = _cursor; i < all.Count; i++) {
            var evt = all[i];
            var rule = _rules.Resolve(evt.Kind);
            if (!rule.Hint || !_rules.IsEnabled(rule)) continue;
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
        _cursor = all.Count;
    }

    private void DeliverDue(
        List<PendingEvent> pending, TimeSpan interval, ref DateTimeOffset lastAt, DateTimeOffset now,
        long lastTodoGen, long currentTodoGen, List<PerceptionEvent> events) {
        if (pending.Count == 0) return;
        var due = now - lastAt >= eventIntervalOverride(pending[0].Level, interval)
            || (currentTodoGen != lastTodoGen);
        if (!due) return;
        foreach (var item in pending)
            events.Add(ToPerception(item, PerceptionEventSeverity.MustNotify));
        pending.Clear();
        lastAt = now;
    }

    private static TimeSpan eventIntervalOverride(RuntimeEventDeliveryLevel level, TimeSpan fallback) =>
        level.IntervalSeconds > 0 ? TimeSpan.FromSeconds(level.IntervalSeconds) : fallback;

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
        var xml = EnvironmentConflictFormatter.FormatBootstrap(_initialConflicts, 560);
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

    private TimeSpan NowInterval(string levelName, int fallbackSeconds) {
        if (_rules.DeliveryLevels.TryGetValue(levelName, out var level) && level.IntervalSeconds > 0)
            return TimeSpan.FromSeconds(level.IntervalSeconds);
        return TimeSpan.FromSeconds(fallbackSeconds);
    }

    private int SafeEventCount() {
        try {
            return _log.ReadAllEvents().Count;
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-ENV] read baseline failed: {ex.Message}");
            return 0;
        }
    }

    private static string Escape(string text) =>
        System.Security.SecurityElement.Escape(text) ?? string.Empty;

    private sealed record PendingEvent(EnvironmentEvent Event, RuntimeEventRule Rule, RuntimeEventDeliveryLevel Level);
}