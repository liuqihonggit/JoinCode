namespace JoinCode.PerceptionDaemon;

/// <summary>独立进程日志 — 简单 stdout 带 UTC 时间戳（自动拉起时隐藏窗口，手工启动可见）。</summary>
internal static class PerceptionDaemonLog {
    /// <summary>输出一行诊断。</summary>
    /// <param name="message">日志文本。</param>
    internal static void Write(string message) =>
        Console.WriteLine($"{DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)} [PERCEPTION-DAEMON] {message}");
}

/// <summary>
/// 感知独立进程核心 — Actor 邮箱单线程状态机：所有 HTTP 命令与定时评估在同一循环内串行执行，
/// 无显式锁；watch 注册表与持久化状态只由该循环读写（ADR 0244）。
/// </summary>
internal sealed class PerceptionDaemonHost {
    private const int MaxSubjectChars = 160;
    private const int MaxSessionChars = 128;
    private const int MaxEventChars = 240;

    private readonly PerceptionDaemonOptions _options;
    private readonly IFileSystem _fs;
    private readonly PerceptionWatchProbe _probe;
    private readonly WatchdogTelemetryReporter _watchdogReporter;
    private readonly Dictionary<WatchId, PerceptionDaemonWatchView> _watches = new();
    private readonly Channel<Action> _mailbox = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions {  // style-allow: unbounded — Actor 单线程串行邮箱，HTTP 命令与定时 tick 均汇入此队列
        SingleReader = true,
        SingleWriter = false,
    });
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private long _lastActivityTicks = DateTimeOffset.UtcNow.UtcTicks;
    private long _sequence;
    private long _ticks;
    private int _nextWatchNumber = 1;

    /// <summary>注入选项与文件系统抽象。</summary>
    /// <param name="options">运行参数。</param>
    /// <param name="fileSystem">文件系统抽象。</param>
    internal PerceptionDaemonHost(PerceptionDaemonOptions options, IFileSystem fileSystem) {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(fileSystem);
        _options = options;
        _fs = fileSystem;
        _probe = new PerceptionWatchProbe(fileSystem);
        _watchdogReporter = new WatchdogTelemetryReporter(options.TelemetryOtlpEndpoint, fileSystem);
    }

    /// <summary>从持久化状态文件恢复未过期 watch（启动前单线程调用）。</summary>
    internal void Load() {
        if (!_fs.FileExists(_options.StateFilePath)) return;
        try {
            var json = SyncFileReader.ReadAllText(_fs, _options.StateFilePath);
            var state = RelaxedJsonSerializer.Deserialize<PerceptionDaemonStateFile>(json, PerceptionDaemonJsonContext.Default);
            if (state is null || state.Version != 1) return;
            _nextWatchNumber = Math.Max(1, state.NextWatchNumber);
            _sequence = Math.Max(0, state.NextSequence - 1);
            var now = DateTimeOffset.UtcNow;
            foreach (var view in state.Watches) {
                if (view.WatchId.IsEmpty || view.ExpiresAt <= now) continue;
                view.NextCheckAt = now;
                _watches[view.WatchId] = view;
                _sequence = Math.Max(_sequence, view.TriggeredSeq);
            }
            PerceptionDaemonLog.Write($"state loaded watches={_watches.Count} cursor={_sequence}");
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            PerceptionDaemonLog.Write($"state load failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>持久化当前 watch 与游标（仅循环线程/退出收尾调用）。</summary>
    internal void Persist() {
        try {
            var state = new PerceptionDaemonStateFile {
                NextWatchNumber = _nextWatchNumber,
                NextSequence = _sequence + 1,
                Watches = _watches.Values
                    .OrderBy(static view => view.CreatedAt)
                    .ThenBy(static view => view.WatchId)
                    .Select(Clone)
                    .ToList(),
            };
            var json = RelaxedJsonSerializer.Serialize(state, PerceptionDaemonJsonContext.Default);
            var directory = Path.GetDirectoryName(_options.StateFilePath);
            if (!string.IsNullOrEmpty(directory) && !_fs.DirectoryExists(directory)) _fs.CreateDirectory(directory);
            _fs.WriteAllText(_options.StateFilePath, json, new UTF8Encoding(false)).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 状态持久化由 Actor 单线程循环/退出收尾调用，只写小体积状态文件
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            PerceptionDaemonLog.Write($"state persist failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>把一次操作投递到 Actor 邮箱并等待结果 — 外部 HTTP 线程唯一入口。</summary>
    /// <typeparam name="T">结果类型。</typeparam>
    /// <param name="action">在循环线程执行的操作。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>操作结果。</returns>
    internal Task<T> InvokeAsync<T>(Func<T> action, CancellationToken cancellationToken) {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_mailbox.Writer.TryWrite(() => {
                Touch();
                try {
                    completion.TrySetResult(action());
                } catch (Exception ex) {
                    completion.TrySetException(ex);
                }
            })) {
            completion.TrySetException(new ObjectDisposedException(nameof(PerceptionDaemonHost)));
        }
        return completion.Task.WaitAsync(cancellationToken);
    }

    /// <summary>运行 Actor 邮箱循环直到取消或空闲退出。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    internal async Task RunAsync(CancellationToken cancellationToken) {
        var tickDelay = _options.Tick.Value;
        while (!cancellationToken.IsCancellationRequested) {
            while (_mailbox.Reader.TryRead(out var work)) work();
            Tick(DateTimeOffset.UtcNow);
            if (ShouldExitIdle(DateTimeOffset.UtcNow)) {
                PerceptionDaemonLog.Write("idle exit (no active watches)");
                return;
            }

            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            waitCts.CancelAfter(tickDelay);
            try {
                await _mailbox.Reader.WaitToReadAsync(waitCts.Token).ConfigureAwait(false);
            } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
                // tick 到期，回到循环执行 Tick
            }
        }
    }

    /// <summary>构建健康响应（循环线程内调用）。</summary>
    internal PerceptionDaemonHealthResponse BuildHealth() {
        var armed = _watches.Values.Count(static view => view.Status == PerceptionDaemonWatchStatuses.Armed);
        var triggered = _watches.Values.Count(static view => view.Status == PerceptionDaemonWatchStatuses.Triggered);
        return new PerceptionDaemonHealthResponse {
            Status = "ok",
            Pid = Environment.ProcessId,
            AppDataHash = _options.AppDataHash,
            StartedAt = _startedAt,
            Ticks = _ticks,
            Watches = _watches.Count,
            Armed = armed,
            Triggered = triggered,
            Cursor = _sequence,
            Version = "1",
        };
    }

    /// <summary>投递一条 watch（循环线程内调用）。</summary>
    internal PerceptionDaemonWatchResponse CreateWatch(PerceptionDaemonWatchRequest request) {
        var validation = ValidateWatch(request);
        if (!string.IsNullOrEmpty(validation.Error)) return new PerceptionDaemonWatchResponse { Error = validation.Error };
        var kind = validation.Kind;
        var target = validation.Target;
        var value = validation.Value;
        if (_watches.Count >= _options.MaxWatches)
            return new PerceptionDaemonWatchResponse { Error = $"watch-limit-reached:{_options.MaxWatches}" };

        var now = DateTimeOffset.UtcNow;
        var intervalMs = ClampInterval(request.IntervalMs);
        var ttlMs = ClampTtl(request.TtlMs);
        var view = new PerceptionDaemonWatchView {
            WatchId = NextWatchId(),
            SessionId = SessionId.From(Clip(string.IsNullOrWhiteSpace(request.SessionId.Value) ? "*" : request.SessionId.Value.Trim(), MaxSessionChars)),
            Kind = kind,
            Target = target,
            Value = value,
            Subject = string.IsNullOrWhiteSpace(request.Subject)
                ? DefaultSubject(kind, target, value)
                : Clip(request.Subject.Trim(), MaxSubjectChars),
            Status = PerceptionDaemonWatchStatuses.Armed,
            CreatedAt = now,
            UpdatedAt = now,
            ExpiresAt = now.AddMilliseconds(ttlMs),
            NextCheckAt = now.AddMilliseconds(intervalMs),
            Checks = 0,
            Baseline = _probe.CaptureBaseline(kind, target),
            IntervalMs = intervalMs,
            Reason = string.Empty,
        };
        _watches[view.WatchId] = view;
        Persist();
        PerceptionDaemonLog.Write($"watch added id={view.WatchId} session={view.SessionId} kind={kind} intervalMs={intervalMs} ttlMs={ttlMs}");
        return new PerceptionDaemonWatchResponse { Watch = Clone(view) };
    }

    /// <summary>移除一条 watch（循环线程内调用）。</summary>
    internal PerceptionDaemonWatchRemoveResponse RemoveWatch(WatchId watchId) {
        if (watchId.IsEmpty) return new PerceptionDaemonWatchRemoveResponse { Error = "missing-id" };
        if (!_watches.Remove(watchId))
            return new PerceptionDaemonWatchRemoveResponse { WatchId = watchId, Removed = false, Error = "not-found" };
        Persist();
        PerceptionDaemonLog.Write($"watch removed id={watchId}");
        return new PerceptionDaemonWatchRemoveResponse { WatchId = watchId, Removed = true };
    }

    /// <summary>列出 watch；session 为空或 * 时列出全部（循环线程内调用）。</summary>
    internal PerceptionDaemonWatchListResponse ListWatches(SessionId? sessionId) {
        if (PruneExpired(DateTimeOffset.UtcNow)) Persist();
        var watches = _watches.Values
            .Where(view => IsVisible(view, sessionId))
            .OrderBy(static view => view.CreatedAt)
            .ThenBy(static view => view.WatchId)
            .Select(Clone)
            .ToList();
        return new PerceptionDaemonWatchListResponse { Watches = watches };
    }

    /// <summary>构建会话可见的句柄/事件/条件评估快照（循环线程内调用）。</summary>
    internal PerceptionDaemonSnapshotResponse BuildSnapshot(SessionId? sessionId, long since) {
        var now = DateTimeOffset.UtcNow;
        if (PruneExpired(now)) Persist();
        var visible = _watches.Values
            .Where(view => IsVisible(view, sessionId))
            .OrderBy(static view => view.CreatedAt)
            .ThenBy(static view => view.WatchId)
            .ToList();
        return new PerceptionDaemonSnapshotResponse {
            ServedAt = now,
            Pid = Environment.ProcessId,
            Status = "ok",
            AppDataHash = _options.AppDataHash,
            Cursor = _sequence,
            Handles = BuildHandles(visible, now),
            Events = BuildEvents(visible, since),
            Evaluations = BuildEvaluations(visible),
        };
    }

    private List<PerceptionDaemonHandle> BuildHandles(IReadOnlyList<PerceptionDaemonWatchView> visible, DateTimeOffset now) =>
        visible.Select(view => new PerceptionDaemonHandle {
            HandleId = HandleId.From($"watch:{view.WatchId}"),
            Subject = view.Subject,
            Kind = nameof(PerceptionSourceKind.Remote),
            ElapsedText = FormatElapsed(now - view.CreatedAt),
            ActiveElapsedMs = Math.Max(0, (long)(now - view.CreatedAt).TotalMilliseconds),
            StartedAt = view.CreatedAt,
            InspectHint = $"jcc perception watch list --session {view.SessionId}",
            SameTargetCount = 1,
        }).ToList();

    private List<PerceptionDaemonEvent> BuildEvents(IReadOnlyList<PerceptionDaemonWatchView> visible, long since) =>
        visible
            .Where(view => view.Status == PerceptionDaemonWatchStatuses.Triggered
                && view.TriggeredSeq > since
                && view.TriggeredSeq <= _sequence)
            .Select(view => new PerceptionDaemonEvent {
                EventId = $"perception-watch:{view.WatchId}:triggered",
                Kind = nameof(PerceptionSourceKind.Remote),
                Severity = nameof(PerceptionEventSeverity.MustDeliver),
                Text = Clip(
                    $"感知任务已达标：{view.Subject}（{view.Kind} {view.Target}：{view.Reason}）；"
                    + $"可执行 jcc perception watch remove --id {view.WatchId} 清理",
                    MaxEventChars),
                Marker = $"perception-watch:{view.WatchId}",
                CapturedAt = view.TriggeredAt ?? view.UpdatedAt,
            })
            .ToList();

    private static List<PerceptionDaemonEvaluation> BuildEvaluations(IReadOnlyList<PerceptionDaemonWatchView> visible) =>
        visible.Count == 0
            ? [new PerceptionDaemonEvaluation {
                RuleId = PerceptionRuleIds.DaemonWatchesActive,
                RuleVersion = "1",
                SubjectKey = "global",
                Status = "not-met",
                ReasonCode = "no-watches",
                Eligible = false,
            }]
            : visible.Select(view => new PerceptionDaemonEvaluation {
                RuleId = PerceptionRuleIds.DaemonWatchesActive,
                RuleVersion = "1",
                SubjectKey = view.WatchId.Value,
                Status = view.Status == PerceptionDaemonWatchStatuses.Triggered ? "met" : "not-met",
                ReasonCode = view.Status == PerceptionDaemonWatchStatuses.Triggered ? "watch-triggered" : "watch-armed",
                Eligible = view.Status == PerceptionDaemonWatchStatuses.Triggered,
            }).ToList();

    private (string Error, string Kind, string Target, string Value) ValidateWatch(PerceptionDaemonWatchRequest request) {
        var kind = (request.Kind ?? string.Empty).Trim().ToLowerInvariant();
        if (!PerceptionDaemonWatchKinds.IsKnown(kind)) return ($"unknown-kind:{kind}", string.Empty, string.Empty, string.Empty);
        var target = (request.Target ?? string.Empty).Trim();
        if (target.Length == 0) return ("missing-target", string.Empty, string.Empty, string.Empty);
        var needsPath = kind.StartsWith("file_", StringComparison.Ordinal) || kind.StartsWith("git_", StringComparison.Ordinal);
        if (needsPath && !Path.IsPathRooted(target)) return ("target-must-be-absolute", string.Empty, string.Empty, string.Empty);
        var value = (request.Value ?? string.Empty).Trim();
        if (PerceptionDaemonWatchKinds.RequiresValue(kind) && value.Length == 0)
            return ("missing-value", string.Empty, string.Empty, string.Empty);
        return (string.Empty, kind, target, value);
    }

    private void Tick(DateTimeOffset now) {
        _ticks++;
        var dirty = PruneExpired(now);
        foreach (var snapshot in _watches.Values.ToArray()) {
            if (snapshot.Status != PerceptionDaemonWatchStatuses.Armed || now < snapshot.NextCheckAt) continue;
            var result = _probe.Evaluate(snapshot.Kind, snapshot.Target, snapshot.Value, snapshot.Baseline, _options.MaxContentBytes);
            var updated = Clone(snapshot);
            updated.Checks++;
            updated.NextCheckAt = now.AddMilliseconds(Math.Max(50, snapshot.IntervalMs));
            updated.UpdatedAt = now;
            if (result.Met) {
                updated.Status = PerceptionDaemonWatchStatuses.Triggered;
                updated.TriggeredAt = now;
                updated.TriggeredSeq = ++_sequence;
                updated.Reason = result.Reason;
                dirty = true;
                PerceptionDaemonLog.Write($"watch triggered id={updated.WatchId} kind={updated.Kind} reason={result.Reason} seq={updated.TriggeredSeq}");
                // 卡死看门狗上报 — heartbeat_stale 达标即客户端卡死/异常退出，由旁观者代报（ADR 0269 二期）
                if (updated.Kind == PerceptionDaemonWatchKinds.HeartbeatStale)
                    _watchdogReporter.ReportHang(updated.WatchId.Value, updated.Target, result.Reason);
            } else if (!string.Equals(updated.Reason, result.Reason, StringComparison.Ordinal)) {
                updated.Reason = result.Reason;
            }
            _watches[updated.WatchId] = updated;
        }
        if (dirty) Persist();
    }

    private bool PruneExpired(DateTimeOffset now) {
        var expired = _watches.Values.Where(view => view.ExpiresAt <= now).Select(static view => view.WatchId).ToArray();
        if (expired.Length == 0) return false;
        foreach (var watchId in expired) {
            if (_watches.Remove(watchId)) PerceptionDaemonLog.Write($"watch expired id={watchId}");
        }
        return true;
    }

    private bool ShouldExitIdle(DateTimeOffset now) {
        if (_options.IdleTimeout.IsZero || _watches.Count > 0) return false;
        var idleTicks = _options.IdleTimeout.Value.Ticks;
        return now.UtcTicks - Volatile.Read(ref _lastActivityTicks) >= idleTicks;
    }

    private void Touch() => Volatile.Write(ref _lastActivityTicks, DateTimeOffset.UtcNow.UtcTicks);

    private WatchId NextWatchId() {
        while (true) {
            var candidate = $"watch-{_nextWatchNumber.ToString("D4", CultureInfo.InvariantCulture)}";
            _nextWatchNumber++;
            if (!_watches.ContainsKey(WatchId.From(candidate))) return WatchId.From(candidate);
        }
    }

    private int ClampInterval(int requested) {
        var value = requested <= 0 ? (int)_options.DefaultInterval.TotalMilliseconds : requested;
        return Math.Clamp(value, (int)_options.MinInterval.TotalMilliseconds, (int)_options.MaxInterval.TotalMilliseconds);
    }

    private int ClampTtl(int requested) {
        var value = requested <= 0 ? (int)_options.DefaultTtl.TotalMilliseconds : requested;
        return Math.Clamp(value, (int)_options.MinTtl.TotalMilliseconds, (int)_options.MaxTtl.TotalMilliseconds);
    }

    private static bool IsVisible(PerceptionDaemonWatchView view, SessionId? sessionId) {
        if (sessionId is not { } sid || sid.IsEmpty || sid.Value == "*") return true;
        return view.SessionId.IsEmpty || view.SessionId.Value == "*" || view.SessionId == sid;
    }

    private static string DefaultSubject(string kind, string target, string value) => kind switch {
        PerceptionDaemonWatchKinds.FileExists => $"等待文件出现：{Path.GetFileName(target)}",
        PerceptionDaemonWatchKinds.FileChanged => $"等待文件变化：{Path.GetFileName(target)}",
        PerceptionDaemonWatchKinds.FileContains => $"等待文件包含「{Clip(value, 40)}」：{Path.GetFileName(target)}",
        PerceptionDaemonWatchKinds.ProcessAlive => $"等待进程存活：{target}",
        PerceptionDaemonWatchKinds.GitHead => $"等待 Git HEAD 变化：{Path.GetFileName(target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))}",
        PerceptionDaemonWatchKinds.GitDirty => $"等待 Git 工作区变脏：{Path.GetFileName(target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))}",
        PerceptionDaemonWatchKinds.HeartbeatStale => $"客户端心跳看门狗：{Path.GetFileName(target)}（停滞>{Clip(value, 12)}ms 判卡死）",
        _ => $"观察 {kind}：{target}",
    };

    private static string FormatElapsed(TimeSpan elapsed) {
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
        if (elapsed.TotalSeconds < 1) return $"{Math.Max(0, (long)elapsed.TotalMilliseconds)}ms";
        if (elapsed.TotalMinutes < 1) return $"{Math.Floor(elapsed.TotalSeconds).ToString("0", CultureInfo.InvariantCulture)}s";
        if (elapsed.TotalHours < 1)
            return $"{Math.Floor(elapsed.TotalMinutes).ToString("0", CultureInfo.InvariantCulture)}m{(int)elapsed.Seconds}s";
        return $"{Math.Floor(elapsed.TotalHours).ToString("0", CultureInfo.InvariantCulture)}h{(int)elapsed.Minutes}m";
    }

    private static string Clip(string text, int max) =>
        text.Length <= max ? text : string.Concat(text.AsSpan(0, Math.Max(1, max - 1)), "…");

    private static PerceptionDaemonWatchView Clone(PerceptionDaemonWatchView view) => new() {
        WatchId = view.WatchId,
        SessionId = view.SessionId,
        Kind = view.Kind,
        Target = view.Target,
        Value = view.Value,
        Subject = view.Subject,
        Status = view.Status,
        CreatedAt = view.CreatedAt,
        UpdatedAt = view.UpdatedAt,
        ExpiresAt = view.ExpiresAt,
        NextCheckAt = view.NextCheckAt,
        TriggeredAt = view.TriggeredAt,
        TriggeredSeq = view.TriggeredSeq,
        Checks = view.Checks,
        Baseline = view.Baseline,
        IntervalMs = view.IntervalMs,
        Reason = view.Reason,
    };
}