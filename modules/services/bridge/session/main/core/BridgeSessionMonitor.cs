
namespace Core.Bridge;

/// <summary>
/// 会话监控职责类 — 从 BridgeMain 提取
/// 包含: 会话完成监控/会话超时监控/全量会话清理
/// 对齐 TS 端: onSessionDone / onSessionTimeout / 优雅关闭流程
/// </summary>
internal sealed class BridgeSessionMonitor {
    private readonly BridgeMain _owner;

    /// <summary>
    /// 构造会话监控器
    /// </summary>
    /// <param name="owner">宿主 BridgeMain 实例</param>
    internal BridgeSessionMonitor(BridgeMain owner) {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
    }

    /// <summary>
    /// 监控会话完成 — 对齐 TS 端: onSessionDone 回调
    /// </summary>
    internal async Task MonitorSessionCompletionAsync(
        BridgeConfig config, BridgeWorkItem work, BridgeSubprocessHandle handle, CancellationToken ct) {
        BridgeSubprocessStatus rawStatus;
        try {
            rawStatus = await handle.Done.ConfigureAwait(false);
        } catch (Exception ex) {
            rawStatus = BridgeSubprocessStatus.Failed;
            _owner.Services.Logger?.LogWarning(ex, "BridgeMain: session {SessionId} failed with exception", work.SessionId);
        }

        // wasTimedOut 检测 — 对齐 TS 端: timedOutSessions.delete(sessionId)
        var wasTimedOut = _owner.Services.Tracker.Sessions.RemoveTimedOut(work.SessionId);
        var status = wasTimedOut && rawStatus == BridgeSubprocessStatus.Interrupted
            ? BridgeSubprocessStatus.Failed
            : rawStatus;
        var compatId = _owner.GetCompatId(work.SessionId);
        var durationMs = _owner.Services.Tracker.Sessions.GetDurationMs(work.SessionId, _owner.Services.Clock);
        _owner.Services.Logger?.LogInformation("BridgeMain: session {SessionId} done, status={Status}, duration={Duration}ms",
            work.SessionId, status, durationMs);
        _owner.TelemetryCount("tengu_bridge_session_done", new Dictionary<string, string> {
            ["status"] = status.ToString().ToLowerInvariant(),
            ["duration_ms"] = durationMs.ToString(),
        });
        _owner._deps.BridgeLogger?.ClearStatus();
        LogCompletionStatus(status, wasTimedOut, handle, compatId, durationMs);

        _owner.CleanupSessionTracking(work.SessionId);
        await CleanupWorktreeAsync(work, ct).ConfigureAwait(false);
        if (status != BridgeSubprocessStatus.Interrupted) {
            await _owner.Services.WorkApi.StopWorkWithRetryAsync(_owner.EnvironmentId, work.WorkId, ct).ConfigureAwait(false);
            _owner.Services.Tracker.WorkCompletion.Mark(work.WorkId);
        }
        if (status != BridgeSubprocessStatus.Interrupted && !_owner.Run.IsResuming && _owner._deps.ArchiveSession is not null) {
            await ArchiveSessionAsync(work, ct).ConfigureAwait(false);
        }
        _owner.Run.TokenRefresh?.Cancel(work.SessionId);
        _owner._deps.CapacityWake?.WakeUp();
        if (status != BridgeSubprocessStatus.Interrupted && _owner.Run.LoopCts is { IsCancellationRequested: false }
            && config.SpawnMode == BridgeSpawnMode.SingleSession) {
            _owner.Services.Logger?.LogInformation("BridgeMain: single-session mode, session done — exiting loop");
            await _owner.Run.LoopCts.CancelAsync().ConfigureAwait(false);
        }
    }

    private void LogCompletionStatus(
        BridgeSubprocessStatus status, bool wasTimedOut, BridgeSubprocessHandle handle, CompatId compatId, long durationMs) {
        // 按状态调用 logger — 对齐 TS 端: switch(status)
        switch (status) {
            case BridgeSubprocessStatus.Completed:
                _owner.Services.Logger?.LogInformation("BridgeMain: session {SessionId} completed ({DurationMs}ms)", compatId, durationMs);
                break;
            case BridgeSubprocessStatus.Failed:
                // 超时杀掉的会话已由 onSessionTimeout 记录过日志，关机中断也跳过
                if (!wasTimedOut && !_owner.Run.LoopCts?.IsCancellationRequested != true) {
                    var stderrSummary = handle.StderrLines.Any() ? string.Join("\n", handle.StderrLines) : null;
                    var failureMessage = stderrSummary ?? "Process exited with error";
                    _owner.Services.Logger?.LogError("BridgeMain: session {SessionId} failed: {Error}", compatId, failureMessage);
                }
                break;
            case BridgeSubprocessStatus.Interrupted:
                _owner.Services.Logger?.LogDebug("BridgeMain: session {SessionId} interrupted", compatId);
                break;
        }
    }

    private async Task CleanupWorktreeAsync(BridgeWorkItem work, CancellationToken ct) {
        // 清理 worktree — 对齐 TS 端: cleanupWorktree
        if (!_owner.Services.Tracker.Sessions.RemoveWorktree(work.SessionId, out var worktreePath)
            || _owner._deps.WorktreeService is null) return;
        try {
            await _owner._deps.WorktreeService.RemoveAgentWorktreeAsync(
                AgentId.From(work.SessionId.Value), force: false, cancellationToken: ct).ConfigureAwait(false);
            _owner.Services.Logger?.LogInformation("BridgeMain: cleaned up worktree for session {SessionId}", work.SessionId);
        } catch (Exception ex) {
            _owner.Services.Logger?.LogDebug(ex, "BridgeMain: worktree cleanup failed for {SessionId} (non-fatal)", work.SessionId);
        }
    }

    private async Task ArchiveSessionAsync(BridgeWorkItem work, CancellationToken ct) {
        // 归档会话 — 对齐 TS 端: archiveSession(compatId)
        try {
            var archiveId = _owner.GetCompatId(work.SessionId);
            if (_owner._deps.ArchiveSession is not { } archive) return;
            await archive(archiveId.Value, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            _owner.Services.Logger?.LogDebug(ex, "BridgeMain: archive failed for {SessionId} (non-fatal)", work.SessionId);
        }
    }


    /// <summary>
    /// 监控会话超时 — 对齐 TS 端: onSessionTimeout
    /// </summary>
    internal async Task MonitorSessionTimeoutAsync(
        BridgeConfig config, BridgeWorkItem work, BridgeSubprocessHandle handle,
        int timeoutMs, CancellationToken ct) {
        try {
            await Task.Delay(timeoutMs, ct).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            return;
        }

        // 超时: 终止子进程
        if (handle.IsRunning && !_owner.Services.Tracker.Sessions.IsTimedOut(work.SessionId)) {
            _owner.Services.Tracker.Sessions.MarkTimedOut(work.SessionId);
            var compatId = _owner.GetCompatId(work.SessionId);
            var timeoutMsg = $"Session timed out after {timeoutMs}ms";
            _owner.Services.Logger?.LogWarning("BridgeMain: session {SessionId} timed out after {TimeoutMs}ms",
                work.SessionId, timeoutMs);
            // 对齐 TS 端: logEvent("tengu_bridge_session_timeout", {timeout_ms})
            _owner.TelemetryCount("tengu_bridge_session_timeout", new Dictionary<string, string> {
                ["timeout_ms"] = timeoutMs.ToString(),
            });
            handle.Kill();
        }
    }

    /// <summary>
    /// 清理所有会话 — 对齐 TS 端: 优雅关闭流程
    /// </summary>
    internal async Task CleanupAllSessionsAsync(BridgeConfig config, CancellationToken ct) {
        if (_owner.Services.Tracker.Sessions.Count == 0) return;

        _owner.Services.Logger?.LogInformation("BridgeMain: cleaning up {Count} sessions", _owner.Services.Tracker.Sessions.Count);

        // 1. SIGTERM 所有活跃子进程
        var handles = _owner.Services.Tracker.Sessions.GetAllHandles().ToList();
        await _owner._deps.Spawner.ShutdownAllAsync(handles, ct).ConfigureAwait(false);

        // 2. 停止所有工作项
        var workIds = _owner.Services.Tracker.Sessions.GetAllWorkIds().ToList();
        foreach (var workId in workIds) {
            await _owner.Services.WorkApi.SafeStopWorkAsync(_owner.EnvironmentId, workId, ct).ConfigureAwait(false);
        }

        // 3. 归档所有会话 — 对齐 TS 端: archiveSession(compatId)
        if (_owner._deps.ArchiveSession is not null) {
            var sessionIds = _owner.Services.Tracker.Sessions.GetAllSessionIds().ToList();
            foreach (var sessionId in sessionIds) {
                try {
                    var archiveId = _owner.GetCompatId(sessionId);
                    await _owner._deps.ArchiveSession(archiveId.Value, ct).ConfigureAwait(false);
                } catch (Exception ex) {
                    _owner.Services.Logger?.LogDebug(ex, "BridgeMain: archive failed for {SessionId} (non-fatal)", sessionId);
                }
            }
        }

        // 4. 清理 worktree — 对齐 TS 端: 清理所有会话的 worktree
        var worktreeSessionIds = _owner.Services.Tracker.Sessions.GetAllWorktreeSessionIds().ToList();
        if (worktreeSessionIds.Count > 0 && _owner._deps.WorktreeService is not null) {
            foreach (var sessionId in worktreeSessionIds) {
                try {
                    await _owner._deps.WorktreeService.RemoveAgentWorktreeAsync(
                        AgentId.From(sessionId.Value), force: true, cancellationToken: ct).ConfigureAwait(false);
                } catch (Exception ex) {
                    _owner.Services.Logger?.LogDebug(ex, "BridgeMain: worktree cleanup failed for {SessionId} (non-fatal)", sessionId);
                }
            }
        }

        // 5. 清理跟踪
        _owner.Services.Tracker.ClearAll();

        // 6. 等待待清理任务 — 对齐 TS 端: pendingCleanups
        if (!_owner.Services.PendingCleanups.IsEmpty) {
            try {
                var cleanups = _owner.Services.PendingCleanups.Keys.ToArray();
                await Task.WhenAll(cleanups).WaitAsync(
                    FeatureFlagCatalog.GetTimeSpan("BridgeSessionMonitor.DurationMs"), ct).ConfigureAwait(false);
            } catch (Exception ex) {
                _owner.Services.Logger?.LogDebug(ex, "BridgeMain: pending cleanups timeout (non-fatal)");
            }
        }
    }
}