namespace Core.Query.Perception;

/// <summary>
/// 显式流程感知源（DSG075 / ADR 0233）— 把人类意图、OS、项目、Git、会话环境切换五个状态机投影给 AI。
/// <para>每个查询首步输出流程事实卡（MustNotify），跨电脑/换目录/工具链变化用 MustDeliver；
/// 收尾 FlushForEnd 驱动意图状态机完成 清理→审核，不额外产生必达事件。</para>
/// </summary>
public sealed class SituationPerceptionSource : IPerceptionSource, IEndFlushPerceptionSource {
    private const int EventBudget = 220;

    private readonly SituationSession _session;
    private readonly SituationHost _host;
    private readonly Func<SituationHost>? _hostProbe;
    private bool _firstCollect = true;
    private bool _forceFlush;
    private bool _switchAlertDelivered;
    private bool _midQuerySwitchWarned;
    private string _lastHostKey;

    /// <summary>创建流程感知源。</summary>
    /// <param name="session">已采集并驱动状态机的感知会话。</param>
    /// <param name="hostProbe">可选主机快照探针（测试注入）；默认捕获当前主机。</param>
    public SituationPerceptionSource(SituationSession session, Func<SituationHost>? hostProbe = null) {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _hostProbe = hostProbe;
        _host = session.Snapshot.Host;
        _lastHostKey = _host.HostKey;
        _switchAlertDelivered = !session.Switch.HasChanges;
    }

    /// <inheritdoc />
    public string Name => "situation";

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
                _session.TryStartAction();
                AppendInitialFlowEvents(events);
            }

            if (_forceFlush) {
                _forceFlush = false;
                var finalState = _session.FinalizeAtEnd(_switchAlertDelivered);
                events.Add(new PerceptionEvent {
                    EventId = $"flow:intent:final:{finalState}",
                    Kind = PerceptionSourceKind.System,
                    Severity = PerceptionEventSeverity.Advisory,
                    Text = Clip($"流程[intent]={finalState} cleanup={OrPending(_session.Intent.CleanupNote)} review={OrPending(_session.Intent.ReviewNote)}"),
                });
            } else if (!wasFirst && !_midQuerySwitchWarned) {
                var current = _hostProbe?.Invoke() ?? SituationHost.Capture(_host.WorkingDirectory);
                if (!string.Equals(current.HostKey, _lastHostKey, StringComparison.OrdinalIgnoreCase)) {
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
            }

            return Task.FromResult(new PerceptionSourceResult { Events = events });
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            Diag.WriteLine($"[PERCEPTION-SITUATION] collect failed: {ex.GetType().Name}: {ex.Message}");
            return Task.FromResult(PerceptionSourceResult.UnavailableResult);
        }
    }

    private void AppendInitialFlowEvents(List<PerceptionEvent> events) {
        var snapshot = _session.Snapshot;
        var intent = _session.Intent;
        AddNotify(events, "intent",
            $"流程[intent]={intent.State} preconditions={(intent.State == IntentPerceptionState.Blocked ? "blocked" : "ok")} cleanup=pending review=pending");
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
            AddNotify(events, "intent:blocked", $"流程[intent]=Blocked reason={_session.CollectionError}");
    }

    private void AppendCommitEvents(List<PerceptionEvent> events, IReadOnlyList<SituationCommit> commits) {
        if (commits.Count == 0) {
            AddNotify(events, "git:history", "流程[git:history] (none)");
            return;
        }
        var chunks = new List<string>();
        var current = new StringBuilder();
        // 预留 "流程[git:history:i/n] " 前缀空间，保证分片后的整条事件不触发 220 字符截断（10 条历史一条都不能丢）
        const int chunkBudget = EventBudget - 40;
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