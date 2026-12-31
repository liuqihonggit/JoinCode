namespace Core.Bridge;

/// <summary>
/// Bridge 工作处理 — 从 BridgeMain 提取的工作项处理逻辑
/// 包含: HandleWorkAsync（入口）→ HandleWorkViaPipelineAsync（管道路径）/ HandleWorkDirectAsync（直接路径）
/// </summary>
internal sealed class BridgeWorkHandler {
    private readonly BridgeMain _owner;

    internal BridgeWorkHandler(BridgeMain owner) => _owner = owner;

    /// <summary>
    /// 处理工作项 — 对齐 TS 端 bridgeMain.ts 的工作处理流程
    /// 流程: 解码 WorkSecret → healthcheck 处理 → ACK(sessionToken) → CCR v2 判断 → 生成子进程
    /// </summary>
    internal async Task HandleWorkAsync(BridgeConfig config, BridgeWorkItem work, CancellationToken ct) {
        if (_owner.Services.HandleWorkPipeline is not null) {
            await HandleWorkViaPipelineAsync(config, work, ct).ConfigureAwait(false);
            return;
        }

        await HandleWorkDirectAsync(config, work, ct).ConfigureAwait(false);
    }

    private async Task HandleWorkViaPipelineAsync(BridgeConfig config, BridgeWorkItem work, CancellationToken ct) {
        var ctx = new HandleWorkContext {
            Config = config,
            Work = work,
            CancellationToken = ct,
            EnvironmentId = _owner.EnvironmentId,
            Tracker = _owner.Services.Tracker,
            StopWorkAsync = (workId, token) => _owner.Services.WorkApi.StopWorkWithRetryAsync(_owner.EnvironmentId, workId, token),
            TrackCleanup = task => _owner.TrackCleanup(task),
            CapacityWake = () => _owner._deps.CapacityWake?.WakeUp(),
            TelemetryCount = (name, props) => _owner.TelemetryCount(name, props),
            Spawner = _owner._deps.Spawner,
            PollConfig = _owner._deps.PollConfig,
            SpawnDir = _owner.DetermineSpawnDir(config, work),
            GetAccessToken = _owner._deps.GetAccessToken,
            PermissionMode = _owner._deps.PermissionMode,
            OnPermissionRequest = _owner._deps.OnPermissionRequest is not null
                ? (req, token) => _owner._deps.OnPermissionRequest(work.SessionId.Value, req, token)
                : null,
            OnActivity = _owner._deps.OnActivity is not null
                ? activity => _owner._deps.OnActivity(work.SessionId.Value, activity)
                : null,
            OnFirstUserMessage = text => _owner.OnFirstUserMessage(work.SessionId, text, config),
        };

        var pipeline = _owner.Services.HandleWorkPipeline;
        if (pipeline is not null) {
            await pipeline.ExecuteAsync(ctx, ct).ConfigureAwait(false);
        }

        if (!ctx.ShortCircuited && ctx.Handle is not null) {
            var compatId = SessionIdCompat.ToCompatSessionId(work.SessionId.Value);
            _owner._deps.BridgeLogger?.AddSession(SessionId.From(compatId), BridgeMain.BuildRemoteSessionUrl(SessionId.From(compatId), config));
            _owner._deps.BridgeLogger?.SetAttached(SessionId.From(compatId));

            if (config.SpawnMode == BridgeSpawnMode.SingleSession) {
                await _owner.Services.PointerManager.WritePointerAsync(config, work.SessionId, _owner.EnvironmentId).ConfigureAwait(false);
                _owner.Services.PointerManager.StartPointerRefreshTimer(config, work.SessionId, _owner.EnvironmentId);
            }

            _ = _owner.MonitorSessionCompletionAsync(config, work, ctx.Handle, ct);

            var timeoutMs = config.SessionTimeoutMs > 0 ? config.SessionTimeoutMs : FeatureFlagCatalog.GetInt("BridgeWorkHandler.SessionTimeoutFallbackMs");
            _ = _owner.MonitorSessionTimeoutAsync(config, work, ctx.Handle, timeoutMs, ct);

            if (ctx.SessionIngressToken is not null && _owner.Run.TokenRefresh is not null) {
                _owner.Run.TokenRefresh.Schedule(work.SessionId, ctx.SessionIngressToken);
            }

            _ = _owner.FetchSessionTitleAsync(work.SessionId, config);
        }
    }

    private async Task HandleWorkDirectAsync(BridgeConfig config, BridgeWorkItem work, CancellationToken ct) {
        _owner.Services.Logger?.LogInformation("BridgeMain: received work, WorkId={WorkId}, SessionId={SessionId}, WorkType={WorkType}",
            work.WorkId, work.SessionId, work.WorkType);
        if (await ShouldSkipWorkAsync(config, work, ct).ConfigureAwait(false)) return;

        var (secret, secretFailed) = DecodeWorkSecret(work, ct);
        if (secretFailed) return;
        var sessionIngressToken = secret?.SessionIngressToken ?? work.SessionIngressToken;
        if (await HandleHealthcheckOrExistingSessionAsync(work, sessionIngressToken, ct).ConfigureAwait(false)) return;
        if (!await AcknowledgeWorkAsync(work, sessionIngressToken, ct).ConfigureAwait(false)) return;

        // ===== P0-2: CCR v2 路径 / v1 路径 =====
        await BridgeRuntimeGate.WaitForNetworkAsync(_owner.Services.NetworkService, _owner.Services.Logger, ct).ConfigureAwait(false);
        var (sdkUrl, useCcrV2, workerEpoch, ccrFailed) = await ResolveSdkRouteAsync(config, work, secret, sessionIngressToken, ct).ConfigureAwait(false);
        if (ccrFailed) return;

        var (spawnDir, createdWorktreePath, worktreeFailed) = await PrepareWorktreeAsync(config, work, ct).ConfigureAwait(false);
        if (worktreeFailed) return;

        var spawnOptions = BuildSpawnOptions(config, work, sdkUrl, sessionIngressToken, spawnDir, useCcrV2, workerEpoch);
        var (handle, spawnFailed) = await SpawnWithCleanupAsync(spawnOptions, work, createdWorktreePath, ct).ConfigureAwait(false);
        if (spawnFailed || handle is null) return;
        await RegisterStartedSessionAsync(config, work, handle, sessionIngressToken, createdWorktreePath, useCcrV2, ct).ConfigureAwait(false);
    }

    private async Task<bool> ShouldSkipWorkAsync(BridgeConfig config, BridgeWorkItem work, CancellationToken ct) {
        // 容量检查 — 对齐 TS 端: activeSessions.size >= config.maxSessions
        if (_owner.Services.Tracker.Sessions.Count >= config.MaxSessions) {
            _owner.Services.Logger?.LogWarning("BridgeMain: at capacity, skipping work {WorkId}", work.WorkId);
            return true;
        }
        // 去重检查 — 对齐 TS 端: completedWorkIds（服务端可能在处理 stopWork 前重新投递过期工作项）
        if (!_owner.Services.Tracker.WorkCompletion.IsCompleted(work.WorkId)) return false;
        _owner.Services.Logger?.LogDebug("BridgeMain: skipping duplicate work {WorkId}", work.WorkId);
        // 容量节流 — at-capacity 时 sleep 一段时间避免 tight-loop 空转
        if (_owner.Services.Tracker.Sessions.Count >= config.MaxSessions) {
            var pollConfig = _owner._deps.PollConfig;
            var delayMs = pollConfig?.NonExclusiveHeartbeatIntervalMs > 0
                ? pollConfig.NonExclusiveHeartbeatIntervalMs
                : pollConfig?.HeartbeatIntervalMs ?? FeatureFlagCatalog.GetInt("BridgeWorkHandler.HeartbeatIntervalFallbackMs");
            try {
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) { }
        }
        return true;
    }

    private (BridgeWorkSecret? Secret, bool Failed) DecodeWorkSecret(BridgeWorkItem work, CancellationToken ct) {
        // ===== P0-1: 解码 WorkSecret — 解码后的 session_ingress_token 用于 ACK、spawn、tokenRefresh =====
        if (string.IsNullOrEmpty(work.Secret)) return (null, false);
        try {
            var secret = BridgeWorkSecretDecoder.DecodeWorkSecret(work.Secret);
            _owner.Services.Logger?.LogDebug("BridgeMain: decoded work secret for WorkId={WorkId}, useCodeSessions={UseCcrV2}",
                work.WorkId, secret.UseCodeSessions);
            return (secret, false);
        } catch (Exception ex) {
            _owner.Services.Logger?.LogError(ex, "BridgeMain: failed to decode work secret for WorkId={WorkId}", work.WorkId);
            _owner.TelemetryCount("tengu_bridge_work_secret_failed");
            // 解码失败 → stopWork（用 OAuth token）+ 标记完成 + 跳过
            _owner.Services.Tracker.WorkCompletion.Mark(work.WorkId);
            _owner.TrackCleanup(_owner.Services.WorkApi.StopWorkWithRetryAsync(_owner.EnvironmentId, work.WorkId, ct));
            return (null, true);
        }
    }

    private async Task<bool> HandleHealthcheckOrExistingSessionAsync(
        BridgeWorkItem work, string? sessionIngressToken, CancellationToken ct) {
        // ===== P0-4: Healthcheck 工作类型处理 =====
        if (string.Equals(work.WorkType, "healthcheck", StringComparison.OrdinalIgnoreCase)) {
            if (sessionIngressToken is not null) {
                await _owner.Services.WorkApi.AckWorkAsync(_owner.EnvironmentId, work.WorkId, sessionIngressToken, ct).ConfigureAwait(false);
            }
            _owner.Services.Logger?.LogDebug("BridgeMain: healthcheck received");
            return true;
        }
        // 已有会话: 使用 secret.session_ingress_token 更新 token
        var existingHandle = _owner.Services.Tracker.Sessions.GetHandle(work.SessionId);
        if (existingHandle is null) return false;
        if (sessionIngressToken is not null && sessionIngressToken != existingHandle.AccessToken) {
            await existingHandle.UpdateAccessTokenAsync(sessionIngressToken, ct).ConfigureAwait(false);
            _owner.Services.Logger?.LogDebug("BridgeMain: updated token for existing session {SessionId}", work.SessionId);
        }
        if (sessionIngressToken is not null) _owner.Services.Tracker.Sessions.UpdateIngressToken(work.SessionId, sessionIngressToken);
        return true;
    }

    private async Task<bool> AcknowledgeWorkAsync(BridgeWorkItem work, string? sessionIngressToken, CancellationToken ct) {
        // ===== P0-5: ACK 使用解码后的 session_ingress_token =====
        if (sessionIngressToken is not null) {
            await _owner.Services.WorkApi.AckWorkAsync(_owner.EnvironmentId, work.WorkId, sessionIngressToken, ct).ConfigureAwait(false);
            return true;
        }
        // 无 sessionToken 时仍尝试 ACK（兼容旧版服务端）
        try {
            await _owner._deps.ApiClient.AcknowledgeWorkAsync(_owner.GetEnvironmentId(), work.WorkId, ct: ct).ConfigureAwait(false);
            return true;
        } catch (Exception ex) {
            _owner.Services.Logger?.LogWarning(ex, "BridgeMain: ACK failed for work {WorkId}", work.WorkId);
            return false;
        }
    }

    private async Task<(string SdkUrl, bool UseCcrV2, int? WorkerEpoch, bool Failed)> ResolveSdkRouteAsync(
        BridgeConfig config, BridgeWorkItem work, BridgeWorkSecret? secret, string? sessionIngressToken, CancellationToken ct) {
        // ===== P0-2: CCR v2 路径 =====
        if (BridgeRuntimeGate.ShouldUseCcrV2(secret?.UseCodeSessions) && secret?.ApiBaseUrl is not null && sessionIngressToken is not null) {
            var sdkUrl = BridgeWorkSecretDecoder.BuildCCRv2SdkUrl(secret.ApiBaseUrl, work.SessionId);
            for (var attempt = 1; attempt <= 2; attempt++) {
                try {
                    var workerEpoch = (int)await BridgeWorkSecretDecoder.RegisterWorkerAsync(
                        sdkUrl, sessionIngressToken, _owner._deps.ApiClient.HttpClient, ct).ConfigureAwait(false);
                    _owner.Services.Logger?.LogInformation(
                        "BridgeMain: CCR v2 registered worker, SessionId={SessionId}, epoch={Epoch}, attempt={Attempt}",
                        work.SessionId, workerEpoch, attempt);
                    return (sdkUrl, true, workerEpoch, false);
                } catch (Exception ex) {
                    if (attempt < 2) {
                        _owner.Services.Logger?.LogDebug(ex,
                            "BridgeMain: CCR v2 registerWorker attempt {Attempt} failed, retrying", attempt);
                        await Task.Delay(FeatureFlagCatalog.GetTimeSpan("BridgeWorkHandler.DelayMs"), ct).ConfigureAwait(false);
                        continue;
                    }
                    _owner.Services.Logger?.LogError(ex,
                        "BridgeMain: CCR v2 worker registration failed for session {SessionId}", work.SessionId);
                    _owner.Services.Tracker.WorkCompletion.Mark(work.WorkId);
                    _owner.TrackCleanup(_owner.Services.WorkApi.StopWorkWithRetryAsync(_owner.EnvironmentId, work.WorkId, ct));
                    _owner._deps.CapacityWake?.WakeUp();
                    return (sdkUrl, false, null, true);
                }
            }
        }
        // v1 路径: buildSdkUrl — 对齐 TS 端: buildSdkUrl(config.sessionIngressUrl, sessionId)
        var ingressUrl = secret?.ApiBaseUrl ?? config.SessionIngressUrl;
        return (BridgeWorkSecretDecoder.BuildSdkUrl(ingressUrl, work.SessionId), false, null, false);
    }

    private async Task<(string SpawnDir, string? CreatedWorktreePath, bool Failed)> PrepareWorktreeAsync(
        BridgeConfig config, BridgeWorkItem work, CancellationToken ct) {
        var spawnDir = _owner.DetermineSpawnDir(config, work);
        if (config.SpawnMode != BridgeSpawnMode.Worktree || _owner._deps.WorktreeService is null) return (spawnDir, null, false);
        try {
            var worktreeResult = await _owner._deps.WorktreeService.CreateAgentWorktreeAsync(
                AgentId.From(work.SessionId.Value), config.Dir, cancellationToken: ct).ConfigureAwait(false);
            if (worktreeResult.Success && worktreeResult.Session?.WorktreePath is { IsEmpty: false }) {
                spawnDir = worktreeResult.Session.WorktreePath.Value;
                _owner.Services.Tracker.Sessions.UpdateWorktree(work.SessionId, worktreeResult.Session.WorktreePath.Value);
                _owner.Services.Logger?.LogInformation("BridgeMain: created worktree for session {SessionId} at {Path}",
                    work.SessionId, worktreeResult.Session.WorktreePath);
                return (spawnDir, worktreeResult.Session.WorktreePath.Value, false);
            }
            // P3-4: 对齐 TS 端 — worktree 创建失败时 stopWork + completedWorkIds，而非 fallback
            _owner.Services.Logger?.LogError("BridgeMain: worktree creation failed for session {SessionId}, stopping work", work.SessionId);
            _owner.Services.Tracker.WorkCompletion.Mark(work.WorkId);
            await _owner.Services.WorkApi.SafeStopWorkAsync(_owner.EnvironmentId, work.WorkId, ct).ConfigureAwait(false);
            return (spawnDir, null, true);
        } catch (Exception ex) {
            _owner.Services.Logger?.LogError(ex, "BridgeMain: worktree creation error for session {SessionId}, stopping work", work.SessionId);
            _owner.Services.Tracker.WorkCompletion.Mark(work.WorkId);
            await _owner.Services.WorkApi.SafeStopWorkAsync(_owner.EnvironmentId, work.WorkId, ct).ConfigureAwait(false);
            return (spawnDir, null, true);
        }
    }

    private BridgeSubprocessOptions BuildSpawnOptions(
        BridgeConfig config, BridgeWorkItem work, string sdkUrl, string? sessionIngressToken,
        string spawnDir, bool useCcrV2, int? workerEpoch) => new() {
        SessionId = work.SessionId,
        SdkUrl = sdkUrl,
        AccessToken = sessionIngressToken ?? _owner._deps.GetAccessToken(),
        Dir = spawnDir,
        DebugLog = config.DebugLog,
        Sandbox = config.Sandbox,
        DebugFile = config.DebugFile,
        PermissionMode = _owner._deps.PermissionMode,
        UseCcrV2 = useCcrV2,
        WorkerEpoch = workerEpoch,
        // 对齐 TS 端 SessionSpawnOpts.onFirstUserMessage — 首条用户消息回调用于派生标题
        OnFirstUserMessage = text => _owner.OnFirstUserMessage(work.SessionId, text, config),
        // 对齐 TS 端 deps.onPermissionRequest / deps.onActivity
        OnPermissionRequest = _owner._deps.OnPermissionRequest is not null
            ? (req, token) => _owner._deps.OnPermissionRequest(work.SessionId.Value, req, token) : null,
        OnActivity = _owner._deps.OnActivity is not null
            ? activity => _owner._deps.OnActivity(work.SessionId.Value, activity) : null,
    };

    private async Task<(BridgeSubprocessHandle? Handle, bool Failed)> SpawnWithCleanupAsync(
        BridgeSubprocessOptions spawnOptions, BridgeWorkItem work, string? createdWorktreePath, CancellationToken ct) {
        try {
            var handle = await _owner._deps.Spawner.SpawnAsync(spawnOptions).ConfigureAwait(false);
            return (handle, false);
        } catch (Exception ex) {
            _owner.Services.Logger?.LogError(ex, "BridgeMain: spawn failed for session {SessionId}", work.SessionId);
            // P3-5: 对齐 TS 端 — spawn 失败时清理已创建的 worktree + completedWorkIds + stopWork
            if (createdWorktreePath is not null && _owner._deps.WorktreeService is not null) {
                try {
                    await _owner._deps.WorktreeService.RemoveAgentWorktreeAsync(
                        AgentId.From(work.SessionId.Value), force: true, cancellationToken: ct).ConfigureAwait(false);
                    _owner.Services.Tracker.Sessions.RemoveWorktree(work.SessionId, out _);
                } catch (Exception cleanupEx) {
                    _owner.Services.Logger?.LogDebug(cleanupEx, "BridgeMain: worktree cleanup after spawn failure for {SessionId} (non-fatal)", work.SessionId);
                }
            }
            _owner.Services.Tracker.WorkCompletion.Mark(work.WorkId);
            await _owner.Services.WorkApi.SafeStopWorkAsync(_owner.EnvironmentId, work.WorkId, ct).ConfigureAwait(false);
            return (null, true);
        }
    }

    private async Task RegisterStartedSessionAsync(
        BridgeConfig config, BridgeWorkItem work, BridgeSubprocessHandle handle, string? sessionIngressToken,
        string? createdWorktreePath, bool useCcrV2, CancellationToken ct) {
        // 注册跟踪
        var compatId = SessionIdCompat.ToCompatSessionId(work.SessionId.Value);
        _owner.Services.Tracker.Sessions.Register(work.SessionId, new BridgeSessionState {
            Handle = handle, StartTime = DateTime.UtcNow, WorkId = work.WorkId,
            IngressToken = sessionIngressToken, WorktreePath = createdWorktreePath,
            CompatId = CompatId.From(compatId), IsV2 = useCcrV2,
        });
        _owner._deps.BridgeLogger?.AddSession(SessionId.From(compatId), BridgeMain.BuildRemoteSessionUrl(SessionId.From(compatId), config));
        _owner._deps.BridgeLogger?.SetAttached(SessionId.From(compatId));
        // 单会话模式: 写入崩溃恢复指针
        if (config.SpawnMode == BridgeSpawnMode.SingleSession) {
            await _owner.Services.PointerManager.WritePointerAsync(config, work.SessionId, _owner.EnvironmentId).ConfigureAwait(false);
            _owner.Services.PointerManager.StartPointerRefreshTimer(config, work.SessionId, _owner.EnvironmentId);
        }
        // 会话完成回调 / 会话超时看门狗 / Token 刷新调度
        _ = _owner.MonitorSessionCompletionAsync(config, work, handle, ct);
        var timeoutMs = config.SessionTimeoutMs > 0 ? config.SessionTimeoutMs : FeatureFlagCatalog.GetInt("BridgeWorkHandler.SessionTimeoutFallbackMs");
        _ = _owner.MonitorSessionTimeoutAsync(config, work, handle, timeoutMs, ct);
        if (sessionIngressToken is not null && _owner.Run.TokenRefresh is not null) {
            _owner.Run.TokenRefresh.Schedule(work.SessionId, sessionIngressToken);
        }
        _owner.Services.Logger?.LogInformation("BridgeMain: session {SessionId} started, active={Active}/{Max}, ccrV2={CcrV2}",
            work.SessionId, _owner.Services.Tracker.Sessions.Count, config.MaxSessions, useCcrV2);
        _owner.TelemetryCount("tengu_bridge_session_started", new Dictionary<string, string> {
            ["active_sessions"] = _owner.Services.Tracker.Sessions.Count.ToString(),
            ["spawn_mode"] = config.SpawnMode.ToValue(),
            ["in_worktree"] = (_owner.Services.Tracker.Sessions.HasWorktree(work.SessionId)).ToString(),
        });
        _ = _owner.FetchSessionTitleAsync(work.SessionId, config);
        _owner._deps.CapacityWake?.WakeUp();
    }

}