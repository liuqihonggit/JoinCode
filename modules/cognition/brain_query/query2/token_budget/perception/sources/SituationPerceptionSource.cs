namespace Core.Query.Perception;

/// <summary>
/// 显式流程感知源（DSG075 / ADR 0237）— 机器感知（OS/项目/Git/会话环境）由主机探测驱动；
/// 人类意图语义由 LLM 通过输出协议填写（AI 可听可不听，不填记 Ignored，不阻断任务）。
/// </summary>
public sealed class SituationPerceptionSource : IPerceptionSource, IEndFlushPerceptionSource, ILlmOutputPerceptionSource, IActionPerceptionSource {
    private const string IntentMarker = "SITUATION_INTENT";
    // 复用感知事件预算参数：每次读取，运行期覆盖立即生效；单条事件不超过 MaxEventChars - 20。
    private static int EventBudget => Math.Clamp(FeatureFlagCatalog.GetInt("PerceptionSession.MaxEventChars") - 20, 120, 560);

    private readonly SituationSession _session;
    private readonly SituationHost _host;
    private readonly Func<SituationHost>? _hostProbe;
    private bool _firstCollect = true;
    private bool _forceFlush;
    private bool _switchAlertDelivered;
    private bool _midQuerySwitchWarned;
    private string _lastHostKey;
    private IntentPerceptionState _lastProjectedIntentState;
    private int _intentTransitionSeq;
    private int _toolCallCount;
    private int _toolFailureCount;

    /// <summary>创建流程感知源。</summary>
    /// <param name="session">已采集并驱动状态机的感知会话。</param>
    /// <param name="hostProbe">可选主机快照探针（测试注入）；默认捕获当前主机。</param>
    public SituationPerceptionSource(SituationSession session, Func<SituationHost>? hostProbe = null) {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _hostProbe = hostProbe;
        _host = session.Snapshot.Host;
        _lastHostKey = _host.HostKey;
        _switchAlertDelivered = !session.Switch.HasChanges;
        _lastProjectedIntentState = session.Intent.State;
    }

    /// <inheritdoc />
    public string Name => PerceptionProviderIds.Situation;

    /// <inheritdoc />
    public PerceptionSourceKind Kind => PerceptionSourceKind.System;

    /// <summary>当前意图流程状态（测试观测用）。</summary>
    public IntentPerceptionState IntentState => _session.Intent.State;

    /// <inheritdoc />
    public void FlushForEnd() => _forceFlush = true;

    /// <inheritdoc />
    public Task<PerceptionSourceResult> CollectAsync(CancellationToken cancellationToken = default) {
        cancellationToken.ThrowIfCancellationRequested();
        try {
            var events = new List<PerceptionEvent>();
            var wasFirst = _firstCollect;
            if (_firstCollect) {
                _firstCollect = false;
                AppendInitialFlowEvents(events);
                _lastProjectedIntentState = _session.Intent.State;
            }

            if (_forceFlush) {
                _forceFlush = false;
                var finalState = _session.FinalizeAtEnd(_switchAlertDelivered, actionSucceeded: _toolFailureCount == 0);
                _lastProjectedIntentState = finalState;
                Diag.WriteLine($"[PERCEPTION-SITUATION] finalize state={finalState} cleanup={_session.Intent.CleanupNote} review={_session.Intent.ReviewNote}");
                var detail = finalState is IntentPerceptionState.Completed or IntentPerceptionState.Failed
                    ? $"cleanup={OrPending(_session.Intent.CleanupNote)} review={OrPending(_session.Intent.ReviewNote)}"
                    : finalState switch {
                        IntentPerceptionState.Ignored => $"cleanup=not-run review=not-run reason={(string.IsNullOrEmpty(_session.Intent.ActionNote) ? "model-unreported" : _session.Intent.ActionNote)}",
                        IntentPerceptionState.Skipped => "cleanup=not-run review=not-run reason=model-judged-irrelevant",
                        IntentPerceptionState.Blocked => $"cleanup=not-run review=not-run reason={OrPending(_session.Intent.PreconditionNote)}",
                        _ => "cleanup=not-run review=not-run",
                    };
                events.Add(new PerceptionEvent {
                    EventId = $"flow:intent:final:{finalState}",
                    Kind = PerceptionSourceKind.System,
                    Severity = PerceptionEventSeverity.Advisory,
                    Text = Clip($"流程[intent]={finalState} {detail}"),
                });
            } else if (!wasFirst) {
                AppendIntentStateIfChanged(events);
                AppendRuntimeSwitchIfNeeded(events);
            }

            return Task.FromResult(new PerceptionSourceResult {
                Events = events,
                Evaluations = wasFirst ? BuildEvaluations() : [],
            });
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-SITUATION] collect failed: {ex.GetType().Name}: {ex.Message}");
            return Task.FromResult(PerceptionSourceResult.UnavailableResult);
        }
    }

    private IReadOnlyList<PerceptionEvaluation> BuildEvaluations() {
        var subjectKey = _host.WorkingDirectory;
        var intentStatus = _session.Unavailable ? PerceptionConditionStatus.Unknown : PerceptionConditionStatus.Met;
        return [
            new PerceptionEvaluation {
                RuleId = PerceptionRuleIds.SituationIntent,
                SubjectKey = subjectKey,
                Status = intentStatus,
                ReasonCode = _session.Intent.State.ToString().ToLowerInvariant(),
                Eligible = !_session.Unavailable,
            },
            new PerceptionEvaluation {
                RuleId = PerceptionRuleIds.SituationOs,
                SubjectKey = subjectKey,
                Status = StateStatus(_session.OsState == OsPerceptionState.Ready, _session.OsState == OsPerceptionState.Degraded),
                ReasonCode = _session.OsState.ToString().ToLowerInvariant(),
                Eligible = _session.OsState == OsPerceptionState.Ready,
            },
            new PerceptionEvaluation {
                RuleId = PerceptionRuleIds.SituationProject,
                SubjectKey = subjectKey,
                Status = StateStatus(_session.ProjectState == ProjectPerceptionState.Ready, _session.ProjectState == ProjectPerceptionState.Degraded),
                ReasonCode = _session.ProjectState.ToString().ToLowerInvariant(),
                Eligible = _session.ProjectState == ProjectPerceptionState.Ready,
            },
            new PerceptionEvaluation {
                RuleId = PerceptionRuleIds.SituationGit,
                SubjectKey = subjectKey,
                Status = StateStatus(_session.GitState == GitPerceptionState.Ready, _session.GitState == GitPerceptionState.Degraded),
                ReasonCode = _session.GitState.ToString().ToLowerInvariant(),
                Eligible = _session.GitState == GitPerceptionState.Ready,
            },
            new PerceptionEvaluation {
                RuleId = PerceptionRuleIds.SituationEnvironmentSwitched,
                SubjectKey = subjectKey,
                Status = _session.Switch.HasChanges ? PerceptionConditionStatus.Met : PerceptionConditionStatus.NotMet,
                ReasonCode = _session.Switch.HasChanges ? string.Join('+', _session.Switch.ChangedAspects) : "no-change",
                Eligible = _session.Switch.HasChanges,
            },
        ];
    }

    private static PerceptionConditionStatus StateStatus(bool ready, bool degraded) =>
        degraded ? PerceptionConditionStatus.Unknown
        : ready ? PerceptionConditionStatus.Met
        : PerceptionConditionStatus.NotMet;

    private void AppendRuntimeSwitchIfNeeded(List<PerceptionEvent> events) {
        if (_midQuerySwitchWarned) return;
        var current = _hostProbe?.Invoke() ?? SituationHost.Capture(_host.WorkingDirectory);
        if (string.Equals(current.HostKey, _lastHostKey, StringComparison.OrdinalIgnoreCase)) return;
        _midQuerySwitchWarned = true;
        _switchAlertDelivered = true;
        events.Add(new PerceptionEvent {
            EventId = $"flow:session:env:runtime-switch:{current.HostKey.GetHashCode(StringComparison.OrdinalIgnoreCase)}",
            Kind = PerceptionSourceKind.System,
            Severity = PerceptionEventSeverity.MustDeliver,
            Text = Clip($"流程[session:environment]=Switched(查询期间) {ShortHost(_lastHostKey)}→{ShortHost(current.HostKey)}；当前快照可能过期，请重新核对工具/项目并下一轮重新探测。"),
        });
        _lastHostKey = current.HostKey;
    }

    private void AppendInitialFlowEvents(List<PerceptionEvent> events) {
        var snapshot = _session.Snapshot;
        var intent = _session.Intent;
        AddNotify(events, "intent",
            $"流程[intent]={intent.State}(LLM填写) 相关才在回复末尾单独一行:SITUATION_INTENT: relevant=yes|no; precondition=ready|blocked; intent=...; note=... 不填=Ignored不阻断");
        AddNotify(events, "os",
            $"流程[os]={_session.OsState} host={snapshot.Host.MachineName} py={(snapshot.PythonPresent ? snapshot.PythonVersion : "missing")} pwsh={(snapshot.PowerShellPresent ? snapshot.PowerShellVersion : "missing")}");
        AddNotify(events, "project",
            $"流程[project]={_session.ProjectState} kind={snapshot.ProjectKind.ToString().ToLowerInvariant()} langs={(snapshot.Languages.Count == 0 ? "none" : string.Join(',', snapshot.Languages))} toolchain={(snapshot.ToolchainReady ? "ready" : "missing:" + string.Join(',', snapshot.MissingTools))}");
        AddNotify(events, "git",
            $"流程[git]={_session.GitState} version={(snapshot.GitPresent ? snapshot.GitVersion : "missing")} repo={(snapshot.IsGitRepo ? "yes" : "no")} branch={(string.IsNullOrEmpty(snapshot.GitBranch) ? "none" : snapshot.GitBranch)}");
        AddNotify(events, "project:docs",
            $"流程[project:docs] {(snapshot.DocConventions.Count == 0 ? "none" : string.Join(',', snapshot.DocConventions))}");

        AppendCommitEvents(events, snapshot.RecentCommits);
        AppendEnvironmentEvents(events);

        if (!string.IsNullOrEmpty(_session.OsError))
            AddNotify(events, "os:degraded", $"流程[os]=Degraded reason={_session.OsError}");
        if (!string.IsNullOrEmpty(_session.ProjectError))
            AddNotify(events, "project:degraded", $"流程[project]=Degraded reason={_session.ProjectError}");
        if (!string.IsNullOrEmpty(_session.GitError))
            AddNotify(events, "git:degraded", $"流程[git]=Degraded reason={_session.GitError}");
        if (_session.Unavailable)
            AddNotify(events, "machine:degraded", $"流程[machine]=Degraded reason={_session.CollectionError}");
    }

    /// <summary>接收 LLM 输出并解析意图填写行 — 只推进到 Ready/Blocked/Skipped，绝不凭文本直接进入 Acting。</summary>
    public void ObserveModelOutput(string? content) {
        if (string.IsNullOrWhiteSpace(content)) return;
        if (!TryParseIntentReport(content, out var report)) return;
        if (!_session.ApplyModelIntentReport(report)) return;
        Diag.WriteLine($"[PERCEPTION-SITUATION] llm-report relevant={report.Relevant} precondition={report.PreconditionMet} state={_session.Intent.State} intent={report.Intent}");
    }

    /// <inheritdoc />
    public void ObserveToolCallStarted(string toolName) {
        if (_session.Intent.State == IntentPerceptionState.Ready)
            _session.TryStartAction();
        if (_session.Intent.State != IntentPerceptionState.Acting) return;
        _toolCallCount++;
        Diag.WriteLine($"[PERCEPTION-SITUATION] action-start tool={toolName} calls={_toolCallCount} state={_session.Intent.State}");
    }

    /// <inheritdoc />
    public void ObserveToolCallCompleted(string toolName, bool succeeded) {
        if (_session.Intent.State != IntentPerceptionState.Acting) return;
        if (!succeeded) _toolFailureCount++;
        Diag.WriteLine($"[PERCEPTION-SITUATION] action-complete tool={toolName} ok={succeeded} calls={_toolCallCount} failures={_toolFailureCount} state={_session.Intent.State}");
    }

    /// <inheritdoc />
    public void ObserveDirectResponse() {
        if (_session.Intent.State != IntentPerceptionState.Ready) return;
        var started = _session.TryStartAction();
        Diag.WriteLine($"[PERCEPTION-SITUATION] direct-response started={started} state={_session.Intent.State}");
    }

    /// <summary>从模型输出中解析 <c>SITUATION_INTENT: key=value; ...</c> 填写行（首个合法行生效）。</summary>
    internal static bool TryParseIntentReport(string content, out LlmIntentPerceptionReport report) {
        report = new LlmIntentPerceptionReport(false, false);
        foreach (var rawLine in content.Split('\n')) {
            var line = rawLine.Trim();
            var markerIndex = line.IndexOf(IntentMarker, StringComparison.OrdinalIgnoreCase);
            if (markerIndex < 0) continue;
            var cursor = markerIndex + IntentMarker.Length;
            while (cursor < line.Length && char.IsWhiteSpace(line[cursor])) cursor++;
            if (cursor < line.Length && (line[cursor] == ':' || line[cursor] == '：')) cursor++;
            var payload = line[cursor..].Trim().Trim('`', '*', ' ');
            if (TryParseReportFields(payload, out report))
                return true;
        }
        return false;
    }

    private static bool TryParseReportFields(string payload, out LlmIntentPerceptionReport report) {
        report = new LlmIntentPerceptionReport(false, false);
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in payload.Split([';', '；'], StringSplitOptions.RemoveEmptyEntries)) {
            var pair = part.Split(['=', ':', '：'], 2);
            if (pair.Length != 2) continue;
            var key = pair[0].Trim().Trim('`', '*', ' ');
            var value = pair[1].Trim().Trim('`', '*', ' ');
            fields[key] = value;
        }
        if (!fields.TryGetValue("relevant", out var relevantRaw) || !TryParseRelevant(relevantRaw, out var relevant))
            return false;
        var preconditionMet = true;
        if (fields.TryGetValue("precondition", out var preconditionRaw)
            && !TryParsePrecondition(preconditionRaw, out preconditionMet))
            return false;
        report = new LlmIntentPerceptionReport(
            relevant,
            preconditionMet,
            fields.GetValueOrDefault("intent") ?? string.Empty,
            fields.GetValueOrDefault("note") ?? string.Empty);
        return true;
    }

    private static bool TryParseRelevant(string raw, out bool relevant) {
        var value = raw.Trim().ToLowerInvariant();
        switch (value) {
            case "yes" or "true" or "1" or "相关" or "是":
                relevant = true;
                return true;
            case "no" or "false" or "0" or "不相关" or "否":
                relevant = false;
                return true;
            default:
                relevant = false;
                return false;
        }
    }

    private static bool TryParsePrecondition(string raw, out bool met) {
        var value = raw.Trim().ToLowerInvariant();
        switch (value) {
            case "ready" or "ok" or "yes" or "true" or "1" or "满足" or "就绪" or "可执行" or "是":
                met = true;
                return true;
            case "blocked" or "no" or "false" or "0" or "阻塞" or "不可" or "不满足" or "否":
                met = false;
                return true;
            default:
                met = false;
                return false;
        }
    }

    private void AppendIntentStateIfChanged(List<PerceptionEvent> events) {
        var state = _session.Intent.State;
        if (state == _lastProjectedIntentState) return;
        _lastProjectedIntentState = state;
        var intent = _session.Intent;
        var detail = state switch {
            IntentPerceptionState.Blocked => $"preconditions=blocked note={OrPending(intent.PreconditionNote)}",
            IntentPerceptionState.Skipped => $"relevant=no note={OrPending(intent.PreconditionNote)}",
            IntentPerceptionState.Acting or IntentPerceptionState.Completed or IntentPerceptionState.Failed =>
                $"relevant={intent.Relevant} preconditions={intent.PreconditionNote} intent={intent.IntentSummary}",
            _ => $"relevant={intent.Relevant} intent={intent.IntentSummary}",
        };
        _intentTransitionSeq++;
        AddNotify(events, $"intent:state:{state}:{_intentTransitionSeq}",
            $"流程[intent]={state} {detail}");
    }

    private void AppendCommitEvents(List<PerceptionEvent> events, IReadOnlyList<SituationCommit> commits) {
        if (commits.Count == 0) {
            AddNotify(events, "git:history", "流程[git:history] (none)");
            return;
        }
        var chunks = new List<string>();
        var current = new StringBuilder();
        // 预留 "流程[git:history:i/n] " 前缀空间，保证分片后的整条事件不触发 220 字符截断（10 条历史一条都不能丢）
        var chunkBudget = EventBudget - 40;
        foreach (var commit in commits.Take(10)) {
            var line = commit.Format();
            if (current.Length > 0 && current.Length + 2 + line.Length > chunkBudget) {
                chunks.Add(current.ToString());
                current.Clear();
            }
            if (current.Length > 0) current.Append("; ");
            current.Append(line);
        }
        if (current.Length > 0) chunks.Add(current.ToString());
        for (var i = 0; i < chunks.Count; i++) {
            AddNotify(events, $"git:history:{i + 1}",
                $"流程[git:history:{i + 1}/{chunks.Count}] {chunks[i]}");
        }
    }

    private void AppendEnvironmentEvents(List<PerceptionEvent> events) {
        var sw = _session.Switch;
        if (sw.HasChanges) {
            var prev = sw.Previous;
            var curr = sw.Current;
            var changed = string.Join(',', sw.ChangedAspects);
            AddMustDeliver(events, "session:environment",
                $"流程[session:environment]=Switched 变化={changed} host:{ShortHost(prev.Host)}→{ShortHost(curr.Host)} cwd:{ShortPath(prev.WorkingDirectory)}→{ShortPath(curr.WorkingDirectory)}");
            AddMustDeliver(events, "session:environment:signature",
                $"流程[session:environment:signature] 旧={prev.Signature} 新={curr.Signature}");
            _switchAlertDelivered = true;
            _lastHostKey = curr.Host;
        } else {
            AddNotify(events, "session:environment",
                $"流程[session:environment]={_session.EnvironmentState} host={ShortHost(_session.Anchor.Host)} cwd={_session.Anchor.WorkingDirectory} sig={_session.Anchor.Signature}");
        }
    }

    private static void AddNotify(List<PerceptionEvent> events, string id, string text) {
        events.Add(new PerceptionEvent {
            EventId = $"flow:{id}",
            Kind = PerceptionSourceKind.System,
            Severity = PerceptionEventSeverity.MustNotify,
            Text = Clip(text),
        });
    }

    private static void AddMustDeliver(List<PerceptionEvent> events, string id, string text) {
        events.Add(new PerceptionEvent {
            EventId = $"flow:{id}:{Guid.NewGuid():N}",
            Kind = PerceptionSourceKind.System,
            Severity = PerceptionEventSeverity.MustDeliver,
            Text = Clip(text),
        });
    }

    private static string Clip(string text) => text.Length <= EventBudget ? text : text[..(EventBudget - 1)] + "…";

    private static string OrPending(string note) => string.IsNullOrEmpty(note) ? "pending" : note;

    private static string ShortHost(string host) {
        if (string.IsNullOrEmpty(host)) return "(none)";
        var first = host.Split('|', 2)[0];
        return first.Length <= 24 ? first : first[..24] + "…";
    }

    private static string ShortPath(string path) {
        if (string.IsNullOrEmpty(path)) return "(none)";
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length <= 2 ? path : "…/" + string.Join('/', parts[^2..]);
    }
}