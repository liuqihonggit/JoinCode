namespace Core.Bridge;

/// <summary>
/// Bridge 优雅关闭处理器 — 对齐 TS 端 SIGINT/SIGTERM 处理。
/// 从 BridgeMain 提取为单一职责类型，通过 BridgeMain 共享状态。
/// </summary>
internal sealed class BridgeShutdownHandler {
    private readonly BridgeMain _owner;

    internal BridgeShutdownHandler(BridgeMain owner)
        => _owner = owner;

    /// <summary>
    /// 请求优雅关闭 — 对齐 TS 端 SIGINT/SIGTERM 处理
    /// </summary>
    internal async Task ShutdownAsync() {
        if (Interlocked.Exchange(ref _owner.Run.IsShuttingDown, 1) != 0) {
            return; // 防重入
        }

        if (_owner.Services.ShutdownPipeline is not null) {
            await ShutdownViaPipelineAsync().ConfigureAwait(false);
            return;
        }

        await ShutdownDirectAsync().ConfigureAwait(false);
    }

    private async Task ShutdownViaPipelineAsync() {
        var ctx = new ShutdownContext {
            IsResuming = _owner.Run.IsResuming,
            FatalExit = _owner.Run.FatalExit,
            EnvironmentId = _owner.EnvironmentId,
            SpawnMode = _owner._deps.Config.SpawnMode,
            ResumePointerDir = _owner.Services.PointerManager.ResumePointerDir,
            Tracker = _owner.Services.Tracker,
            Spawner = _owner._deps.Spawner,
            ApiClient = _owner._deps.ApiClient,
            PointerService = _owner._deps.PointerService,
            WorkingDirectory = _owner._deps.WorkingDirectory,
            ArchiveSession = _owner._deps.ArchiveSession,
            UnregisterKeyboardListener = () => _owner._deps.UnregisterKeyboardListener?.Invoke(),
            LoopCts = _owner.Run.LoopCts,
            LoopTask = _owner.Run.LoopTask,
            PointerRefreshTimer = _owner.Services.PointerManager.RefreshTimer,
        };

        var pipeline = _owner.Services.ShutdownPipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, CancellationToken.None).ConfigureAwait(false);
        }

        _owner.Services.PointerManager.StopRefreshTimer();
    }

    private async Task ShutdownDirectAsync() {
        if (Interlocked.Exchange(ref _owner.Run.IsShuttingDown, 1) != 0) {
            return; // 防重入
        }

        _owner.Services.Logger?.LogInformation("BridgeMain: shutting down...");

        // 注销键盘监听 — 对齐 TS 端: process.stdin.setRawMode(false)
        _owner._deps.UnregisterKeyboardListener?.Invoke();

        // 取消主循环
        await (_owner.Run.LoopCts?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(false);

        // 等待主循环退出
        if (_owner.Run.LoopTask is not null) {
            try {
                await _owner.Run.LoopTask.ConfigureAwait(false);
            } catch (OperationCanceledException) {
            }
        }

        // 优雅关闭所有子进程 — 对齐 TS 端 shutdownGraceMs
        var handles = _owner.Services.Tracker.Sessions.GetAllHandles().ToList();
        if (handles.Count > 0) {
            await _owner._deps.Spawner.ShutdownAllAsync(handles).ConfigureAwait(false);
        }

        // 归档所有已知会话 — 对齐 TS 端: archiveSession(compatId)
        // resume 模式下跳过归档，保留会话供下次 --continue 恢复
        await ArchiveSessionsIfNeededAsync().ConfigureAwait(false);

        // 注销环境
        // 对齐 TS 端: resumable shutdown — resume 模式下跳过注销，保留环境供下次恢复
        await DeregisterEnvironmentAsync().ConfigureAwait(false);

        // 清除崩溃恢复指针 + 停止刷新定时器
        // 对齐 TS 端: resumable shutdown — resume 模式下保留指针文件供下次 --continue
        await _owner.Services.PointerManager.ClearPointerAsync(_owner.Run.IsResuming, _owner._deps.Config.SpawnMode, _owner._deps.WorkingDirectory).ConfigureAwait(false);
        _owner.Services.PointerManager.StopRefreshTimer();

        _owner.Services.Logger?.LogInformation("BridgeMain: shutdown complete");
    }

    private async Task ArchiveSessionsIfNeededAsync() {
        // resume 模式下跳过归档，保留会话供下次 --continue 恢复
        if (!_owner.Run.IsResuming && _owner._deps.ArchiveSession is not null) {
            var sessionsToArchive = _owner.Services.Tracker.Sessions.GetAllCompatIds().ToList();
            if (sessionsToArchive.Count > 0) {
                _owner.Services.Logger?.LogInformation("BridgeMain: archiving {Count} session(s)", sessionsToArchive.Count);
                foreach (var kvp in sessionsToArchive) {
                    try {
                        await _owner._deps.ArchiveSession(kvp.Value.Value, CancellationToken.None).ConfigureAwait(false);
                    } catch (Exception ex) {
                        _owner.Services.Logger?.LogDebug(ex, "BridgeMain: archive failed for {SessionId} (non-fatal)", kvp.Value);
                    }
                }
            }
        } else if (_owner.Run.IsResuming && !_owner.Run.FatalExit) {
            _owner.Services.Logger?.LogInformation($"Resume this session by running `{BrandConstants.CliCommandName} remote-control --continue`");
            _owner.Services.Logger?.LogDebug("BridgeMain: skipping archive+deregister to allow resume");
        }
    }

    private async Task DeregisterEnvironmentAsync() {
        if (_owner.Run.IsResuming || _owner.EnvironmentId is null) return;

        try {
            await _owner._deps.ApiClient.DeregisterEnvironmentAsync(
                _owner.EnvironmentId, CancellationToken.None).ConfigureAwait(false);
            _owner.Services.Logger?.LogInformation("BridgeMain: environment deregistered");
        } catch (Exception ex) {
            _owner.Services.Logger?.LogWarning(ex, "BridgeMain: deregister failed (non-fatal)");
        }
    }
}