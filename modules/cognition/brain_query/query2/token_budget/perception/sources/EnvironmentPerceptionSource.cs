namespace Core.Query.Perception;

/// <summary>
/// 运行时环境感知源（DSG073/DSG074）— 系统级感知能力：第 0 轮环境捕获引导、环境事件按 YAML 策略经状态机投递、收尾前强制 flush。
/// <para>每个查询各自持有实例：以创建时事件日志末尾为基线，不重放历史旧事件、不与其他 bot/子代理抢游标；
/// 每次 ReAct 迭代步首收集：先做一次轻量 Git 快照观测（发现 commit/分支变化），再按策略状态机驱动投递，
/// 触发原语（round_zero / every_step / round / every_commit / interval / timer / flush）由状态转换表显式表达。</para>
/// </summary>
public sealed class EnvironmentPerceptionSource : IPerceptionSource, IEndFlushPerceptionSource {
    private const string GitCommitKind = "git_commit";

    private readonly EnvironmentEventLog _log;
    private readonly RuntimeEventRules _rules;
    private readonly EnvironmentRoundZeroResult _roundZeroResult;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<long> _todoGeneration;
    private readonly string? _workingDirectory;
    private readonly Action<string>? _observe;
    private readonly EnvironmentRoundZeroMachine _roundZeroMachine = new();
    private static readonly int MaxSeenIds = RuntimeEventSettings.MaxSeenEventIds;
    private readonly List<EnvironmentDeliveryMachine> _machines = [];
    private readonly Dictionary<string, EnvironmentDeliveryMachine> _machinesByName = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seenIds = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();
    private long _offset;
    private string _generation = string.Empty;
    private string? _lastEventId;
    private bool _firstCollect = true;
    private bool _forceFlush;
    private long _lastTodoGeneration;

    /// <summary>创建本次查询的环境感知源（测试可注入冲突、时钟、TODO 代数与观测/探测委托）。</summary>
    public EnvironmentPerceptionSource(
        EnvironmentEventLog log,
        RuntimeEventRules rules,
        IReadOnlyList<EnvironmentConflict>? initialConflicts = null,
        Func<DateTimeOffset>? clock = null,
        Func<long>? todoGeneration = null,
        string? workingDirectory = null,
        EnvironmentRoundZeroResult? roundZeroResult = null,
        Action<string>? observe = null) {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _roundZeroResult = roundZeroResult ?? new EnvironmentRoundZeroResult { Conflicts = initialConflicts ?? [] };
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _todoGeneration = todoGeneration ?? (() => EnvironmentPerceptionSignals.TodoGeneration);
        _workingDirectory = workingDirectory;
        _observe = observe;
        _offset = SafeOffset();
        _generation = _log.ReadGeneration();
        _lastEventId = _log.TryGetCurrentLastEventId(out var baselineEventId) ? baselineEventId : null;
        var now = _clock();
        foreach (var level in _rules.DeliveryLevels.Values) {
            var machine = new EnvironmentDeliveryMachine(level, now);
            _machines.Add(machine);
            _machinesByName[level.Name] = machine;
        }
        _lastTodoGeneration = _todoGeneration();
    }

    /// <inheritdoc />
    public string Name => PerceptionProviderIds.Environment;

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.System;

    /// <summary>第 0 轮环境捕获生命周期状态（DSG074，诊断/测试观测用）。</summary>
    public EnvironmentRoundZeroState RoundZeroState => _roundZeroMachine.State;

    /// <inheritdoc />
    public void FlushForEnd() => _forceFlush = true;

    /// <inheritdoc />
    public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        try {
            var now = _clock();
            var events = new List<PerceptionEvent>();
            var evaluations = new List<PerceptionEvaluation>();
            // 每个 ReAct 迭代步首做一次轻量快照比对（纯文件读取），让 ReAct 期间产生的 commit/分支变化能触发 every_commit 原语
            ObserveWorkingDirectory();
            if (_firstCollect) {
                _firstCollect = false;
                // 0 轮 = 捕获环境结果已由 QueryEngine 在感知源 300ms 超时预算之外完成（工具版本/指令文件预检 + Git 冲突探测），
                // 这里驱动第 0 轮生命周期状态机 → 生成可执行推荐 → round_zero 触发经投递状态机注入
                _roundZeroMachine.Begin();
                var captured = _roundZeroResult;
                _roundZeroMachine.CompleteCapture(captured, degraded: false);
                AddRoundZeroEvaluations(captured, evaluations);
                var recommendationCount = EnqueueRoundZero(captured, now);
                _roundZeroMachine.SetRecommendations(recommendationCount);
                DeliverFromMachines(now, roundAdvanced: false, commitArrived: false, roundZero: true, flush: false, events);
                _roundZeroMachine.MarkDelivered();
                Diag.WriteLine($"[PERCEPTION-ENV] round0 state={_roundZeroMachine.State} facts={captured.Facts.Count} conflicts={captured.Conflicts.Count} recommendations={recommendationCount}");
            }
            var commitArrived = PollNewEvents(now);
            var todoGen = _todoGeneration();
            var roundAdvanced = todoGen != _lastTodoGeneration;
            var flush = _forceFlush;
            if (flush) _forceFlush = false;
            DeliverFromMachines(now, roundAdvanced, commitArrived, roundZero: false, flush, events);
            _lastTodoGeneration = todoGen;
            return Task.FromResult(new PerceptionSourceResult { Events = events, Evaluations = evaluations });
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-ENV] collect failed: {ex.GetType().Name}: {ex.Message}");
            return Task.FromResult(PerceptionSourceResult.UnavailableResult);
        }
    }

    private void AddRoundZeroEvaluations(EnvironmentRoundZeroResult captured, List<PerceptionEvaluation> evaluations) {
        var cwd = _workingDirectory ?? string.Empty;
        evaluations.Add(new PerceptionEvaluation {
            RuleId = PerceptionRuleIds.EnvironmentRoundZero,
            RuleVersion = "1",
            SubjectKey = cwd,
            Status = captured.Facts.Count > 0 ? PerceptionConditionStatus.Met : PerceptionConditionStatus.NotMet,
            ReasonCode = captured.Facts.Count > 0 ? "facts-probed" : "no-facts",
            Eligible = captured.Facts.Count > 0,
        });
        evaluations.Add(new PerceptionEvaluation {
            RuleId = PerceptionRuleIds.GitWorktreeOverlap,
            RuleVersion = "1",
            SubjectKey = cwd,
            Status = captured.Conflicts.Count > 0 ? PerceptionConditionStatus.Met : PerceptionConditionStatus.NotMet,
            ReasonCode = captured.Conflicts.Count > 0 ? "conflicts-detected" : "no-conflict",
            Eligible = captured.Conflicts.Count > 0,
            SuppressedReason = captured.Conflicts.Count > 0 && !JccFeatureFlags.PerceptionRecommendationsEnabled
                ? "recommendations-disabled"
                : string.Empty,
        });
    }

    private void ObserveWorkingDirectory() {
        if (string.IsNullOrWhiteSpace(_workingDirectory)) return;
        try {
            if (_observe is not null) {
                _observe(_workingDirectory);
            } else {
                EnvironmentMonitor.Default.Observe(_workingDirectory, scanOverlap: false);
            }
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-ENV] observe failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void DeliverFromMachines(
        DateTimeOffset now, bool roundAdvanced, bool commitArrived, bool roundZero, bool flush, List<PerceptionEvent> events) {
        foreach (var machine in _machines) {
            var delivered = machine.Tick(now, roundAdvanced, commitArrived, roundZero, flush);
            if (delivered.Count == 0) continue;
            var severity = flush || machine.Policy.HasTrigger(RuntimeDeliveryTrigger.EveryStep)
                ? PerceptionEventSeverity.MustDeliver
                : PerceptionEventSeverity.MustNotify;
            foreach (var item in delivered) {
                if (item.RawText is not null) {
                    events.Add(new PerceptionEvent {
                        EventId = string.IsNullOrEmpty(item.EventId) ? $"env-raw:{now.ToUnixTimeMilliseconds()}" : item.EventId,
                        Kind = PerceptionSourceKind.System,
                        Severity = severity,
                        Text = item.RawText,
                        Recommendation = item.Recommendation,
                        CapturedAt = _clock(),
                    });
                } else if (item.Event is not null) {
                    events.Add(ToPerception(item.Event, machine.Policy, severity));
                }
            }
        }
    }

    private bool PollNewEvents(DateTimeOffset now) {
        var generation = _log.ReadGeneration();
        var rotated = !string.Equals(generation, _generation, StringComparison.Ordinal);
        _generation = generation;
        var fresh = _log.ReadSince(rotated ? 0 : _offset, out var nextOffset);
        // 文件被压缩/重写导致偏移失效：跳过保留窗口里已消费/基线之前的旧事件（定位到锚点事件为止）
        var skipUntilAnchor = (rotated || nextOffset < _offset) && !string.IsNullOrEmpty(_lastEventId);
        var skipped = new List<EnvironmentEvent>();
        var commitArrived = false;
        foreach (var evt in fresh) {
            if (skipUntilAnchor) {
                skipped.Add(evt);
                if (string.Equals(evt.Id, _lastEventId, StringComparison.Ordinal))
                    skipUntilAnchor = false;
                continue;
            }
            commitArrived |= ProcessNewEvent(evt, now);
        }
        if (skipUntilAnchor) {
            // 锚点已被压缩裁掉：保留窗口整体位于锚点之后，按已见集合去重后正常处理
            foreach (var evt in skipped)
                commitArrived |= ProcessNewEvent(evt, now);
        }
        _offset = nextOffset;
        return commitArrived;
    }

    private bool ProcessNewEvent(EnvironmentEvent evt, DateTimeOffset now) {
        if (!IsNewEvent(evt)) return false;
        if (!string.IsNullOrEmpty(evt.Id)) _lastEventId = evt.Id;
        var isCommit = string.Equals(evt.Kind, GitCommitKind, StringComparison.Ordinal);
        var rule = _rules.Resolve(evt.Kind);
        if (!rule.Hint || !_rules.IsEnabled(rule)) return isCommit;
        var policy = _rules.ResolveDelivery(rule);
        GetMachine(policy, now).Enqueue(new EnvironmentDeliveryItem {
            EventId = $"env-evt:{evt.Id}",
            Kind = evt.Kind,
            Event = evt,
        }, now);
        return isCommit;
    }

    private EnvironmentDeliveryMachine GetMachine(RuntimeEventDeliveryLevel policy, DateTimeOffset now) {
        if (_machinesByName.TryGetValue(policy.Name, out var machine)) return machine;
        machine = new EnvironmentDeliveryMachine(policy, now);
        _machinesByName[policy.Name] = machine;
        _machines.Add(machine);
        return machine;
    }

    private bool IsNewEvent(EnvironmentEvent evt) {
        if (string.IsNullOrEmpty(evt.Id)) return true;
        if (!_seenIds.Add(evt.Id)) return false;
        _seenOrder.Enqueue(evt.Id);
        while (_seenOrder.Count > MaxSeenIds)
            _seenIds.Remove(_seenOrder.Dequeue());
        return true;
    }

    private int EnqueueRoundZero(EnvironmentRoundZeroResult captured, DateTimeOffset now) {
        // 卡片按全局单事件预算自适应截断（默认 MaxEventChars=240），不再为一张卡片抬高全局上限
        var budget = Math.Clamp(FeatureFlagCatalog.GetInt("PerceptionSession.MaxEventChars") - 16, 120, 560);
        return EnqueueRoundZeroFacts(captured.Facts, now, budget) + EnqueueRoundZeroConflicts(captured.Conflicts, now, budget);
    }

    private int EnqueueRoundZeroFacts(IReadOnlyList<EnvironmentFact> facts, DateTimeOffset now, int budget) {
        if (facts.Count == 0) return 0;
        var rule = _rules.Resolve(PerceptionRuleIds.EnvironmentRoundZero);
        if (!rule.Bootstrap || !rule.Hint || !_rules.IsEnabled(rule)) return 0;
        var effective = _rules.RoundZero.InstallMode == RuntimeRoundZeroConfig.InstallModeOff
            ? facts.Select(static f => f with { InstallCommand = null, InstallTaskId = null }).ToList()
            : facts;
        var xml = EnvironmentRoundZeroFormatter.Format(effective, budget);
        if (xml.Length == 0) return 0;
        var signature = string.Join("|", effective.Select(static f => $"{f.Name}:{f.Present}:{f.Version}:{f.Detail}"));
        EnqueueToPolicy(rule, new EnvironmentDeliveryItem {
            EventId = $"env-round0:{ShortHash(signature)}",
            Kind = PerceptionRuleIds.EnvironmentRoundZero,
            RawText = xml,
        }, now);
        return 1;
    }

    private int EnqueueRoundZeroConflicts(IReadOnlyList<EnvironmentConflict> conflicts, DateTimeOffset now, int budget) {
        if (conflicts.Count == 0) return 0;
        var rule = _rules.Resolve(PerceptionRuleIds.GitWorktreeOverlap);
        if (!rule.Bootstrap || !rule.Hint || !_rules.IsEnabled(rule)) return 0;
        var xml = EnvironmentConflictFormatter.FormatBootstrap(conflicts, budget);
        if (xml.Length == 0) return 0;
        var signature = $"{conflicts[0].CurrentBranch}|{conflicts[0].OtherLabel}|{string.Join(",", conflicts[0].Paths)}";
        var recommendation = JccFeatureFlags.PerceptionRecommendationsEnabled
            ? BuildConflictRecommendation(signature, xml)
            : null;
        EnqueueToPolicy(rule, new EnvironmentDeliveryItem {
            EventId = $"env-bootstrap:{ShortHash(signature)}",
            Kind = PerceptionRuleIds.GitWorktreeOverlap,
            RawText = xml,
            Recommendation = recommendation,
        }, now);
        return 1;
    }

    private static PerceptionRecommendation BuildConflictRecommendation(string signature, string body) =>
        PerceptionCatalog.Default.BuildRecommendation(
            PerceptionRuleIds.GitWorktreeOverlap,
            RecommendationId.From($"rec-conflict-{ShortHash(signature)}"),
            body);

    private void EnqueueToPolicy(RuntimeEventRule rule, EnvironmentDeliveryItem item, DateTimeOffset now) {
        var policy = _rules.ResolveDelivery(rule);
        GetMachine(policy, now).Enqueue(item, now);
    }

    private static string ShortHash(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()[..12];

    private PerceptionEvent ToPerception(EnvironmentEvent evt, RuntimeEventDeliveryLevel level, PerceptionEventSeverity severity) {
        var summary = string.IsNullOrWhiteSpace(evt.Summary)
            ? (string.IsNullOrWhiteSpace(evt.NewValue) ? evt.Kind : evt.NewValue)
            : evt.Summary;
        var content = summary;
        if (evt.Paths.Count > 0) content += "；涉及: " + string.Join(", ", evt.Paths.Take(4));
        var maxChars = Math.Max(60, RuntimeEventSettings.HintMaxChars);
        if (content.Length > maxChars) content = content[..(maxChars - 1)] + "…";
        var escapedKind = Escape(evt.Kind);
        var escapedContent = Escape(content);
        var text = $"[{level.Label}] <environment_hint kind=\"{escapedKind}\" level=\"{Escape(level.Name)}\" ignorable=\"true\">{escapedContent}</environment_hint>";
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
}
