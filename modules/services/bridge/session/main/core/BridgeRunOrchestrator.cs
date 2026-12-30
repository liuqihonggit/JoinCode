namespace Core.Bridge;

/// <summary>
/// Bridge 运行编排器 — 从 BridgeMain 提取的运行入口职责类
/// 包含: RunBridgeFromContextAsync / RunDirectAsync / RunHeadlessAsync
/// 对齐 TS 端 bridgeMain.ts 的三种启动路径
/// </summary>
internal sealed class BridgeRunOrchestrator {
    private readonly BridgeMain _owner;

    internal BridgeRunOrchestrator(BridgeMain owner)
        => _owner = owner ?? throw new ArgumentNullException(nameof(owner));

    internal async Task<BridgeMainResult> RunBridgeFromContextAsync(BridgeRunContext ctx, CancellationToken ct) {
        _owner.Run.IsResuming = ctx.IsResuming;
        _owner.Services.PointerManager.ResumePointerDir = ctx.ResumePointerDir;

        var config = _owner.BuildConfig(ctx.Args, ctx.BaseUrl ?? throw new InvalidOperationException("BaseUrl is required"), ctx.ReuseEnvironmentId, ctx.EffectiveSpawnMode, ctx.IsResuming, ctx.SpawnModeSource);

        try {
            await _owner.RegisterEnvironmentAsync(config, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            return _owner.HandleRegistrationError(ex);
        }

        _owner.Services.Logger?.LogInformation("BridgeMain: environment registered, ID={EnvId}", _owner.EnvironmentId);

        _owner.TelemetryCount("tengu_bridge_started", new Dictionary<string, string> {
            ["max_sessions"] = (ctx.Args.Capacity ?? (ctx.EffectiveSpawnMode == BridgeSpawnMode.SingleSession ? 1 : 5)).ToString(),
            ["has_debug_file"] = (ctx.Args.DebugFile is not null).ToString(),
            ["sandbox"] = ctx.Args.Sandbox.ToString(),
            ["debuglog"] = ctx.Args.DebugLog.ToString(),
            ["heartbeat_interval_ms"] = (_owner._deps.PollConfig?.HeartbeatIntervalMs ?? 30000).ToString(),
            ["spawn_mode"] = ctx.EffectiveSpawnMode?.ToValue() ?? "single-session",
            ["spawn_mode_source"] = ctx.SpawnModeSource.ToValue(),
            ["worktree_available"] = (_owner._deps.IsWorktreeAvailable?.Invoke() ?? false).ToString(),
        });

        var initialSessionId = ctx.ResumeSessionId;
        if (initialSessionId is null) {
            var createdSessionId = await _owner.TryCreateInitialSessionAsync(
                ctx.Args.Name, _owner._deps.PermissionMode, config, ct).ConfigureAwait(false);
            if (createdSessionId is not null) {
                initialSessionId = SessionId.From(createdSessionId);
            }
        }

        ConfigureRuntimeHooks(config, initialSessionId);

        await using var statusTimer = new Timer(_ => _owner.UpdateStatusDisplay(config), null,
            FeatureFlagCatalog.GetTimeSpan("BridgeRunOrchestrator.DurationMs"), FeatureFlagCatalog.GetTimeSpan("BridgeRunOrchestrator.Duration1Ms"));

        _owner.Run.LoopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _owner.Run.LoopTask = _owner.RunBridgeLoopAsync(config, initialSessionId, _owner.Run.LoopCts.Token);
        try {
            await (_owner.Run.LoopTask ?? Task.CompletedTask).ConfigureAwait(false);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            _owner.Services.Logger?.LogInformation("BridgeMain: loop cancelled");
        } catch (Exception ex) {
            _owner.Services.Logger?.LogError(ex, "BridgeMain: loop failed");
            return new BridgeMainResult { Error = $"Loop failed: {ex.Message}" };
        }

        return new BridgeMainResult { Completed = true };
    }

    private void ConfigureRuntimeHooks(BridgeConfig config, SessionId? initialSessionId) {
        if (_owner._deps.RegisterKeyboardListener is not null) {
            _owner._deps.RegisterKeyboardListener(_owner.OnKeyboardInputAsync);
        }

        if (_owner._deps.GetAccessToken is not null) {
            _owner.Run.TokenRefresh = new BridgeTokenRefreshScheduler(
                new TokenRefreshOptions {
                    GetAccessToken = _owner._deps.GetAccessToken,
                    OnRefresh = (sessionId, oauthToken) => {
                        var typedSessionId = SessionId.From(sessionId);
                        if (_owner.Services.Tracker.Sessions.IsV2(typedSessionId)) {
                            _owner.Services.Logger?.LogDebug("BridgeMain: refreshing v2 session {SessionId} via reconnectSession", sessionId);
                            _owner.ReconnectV2SessionFireAndForget(typedSessionId);
                        } else {
                            _owner.UpdateV1SessionTokenFireAndForget(typedSessionId, oauthToken);
                        }
                    },
                    Label = "bridge",
                    Logger = _owner.Services.Logger,
                });
        } else {
            _owner.Run.TokenRefresh = _owner._deps.TokenRefreshScheduler;
        }

        _owner._deps.BridgeLogger?.PrintBanner(config, _owner.GetEnvironmentId());
        _owner._deps.BridgeLogger?.UpdateSessionCount(0, config.MaxSessions, config.SpawnMode);
        if (initialSessionId is not null) {
            var compatId = _owner.GetCompatId(initialSessionId.Value);
            _owner._deps.BridgeLogger?.SetAttached(SessionId.From(compatId.Value));
        }
        if (config.GitRepoUrl is not null || config.Branch is not null) {
            var repoName = BridgeMain.ExtractRepoName(config.GitRepoUrl, _owner._deps.WorkingDirectory);
            _owner._deps.BridgeLogger?.SetRepoInfo(repoName, config.Branch ?? "");
        }
    }

    internal async Task<BridgeMainResult> RunDirectAsync(BridgeMainArgs args, CancellationToken ct) {
        var validation = await ValidateDirectRunAsync(args, ct).ConfigureAwait(false);
        if (validation.Error is { } preError) {
            return preError;
        }
        if (validation.Context is not { } context) {
            return new BridgeMainResult { Error = "Bridge 初始化校验失败" };
        }

        var resume = await ResolveResumeTargetAsync(args, ct).ConfigureAwait(false);
        var (effectiveSpawnMode, spawnModeSource) = await ResolveSpawnModeAsync(args, resume.SessionId, ct).ConfigureAwait(false);
        var isResuming = resume.SessionId is not null;
        _owner.Run.IsResuming = isResuming; // 保存到实例字段 — 可恢复关闭时使用

        var registration = await BuildAndRegisterConfigAsync(
            args, context.BaseUrl, resume.ReuseEnvironmentId, effectiveSpawnMode, spawnModeSource, isResuming, ct).ConfigureAwait(false);
        if (registration.Error is { } registrationError) {
            return registrationError;
        }
        if (registration.Config is not { } config) {
            return new BridgeMainResult { Error = "Bridge 配置构建失败" };
        }

        var initialSessionId = await CreateInitialSessionIfNeededAsync(resume.SessionId, args, config, ct).ConfigureAwait(false);
        SetupRuntimeHelpers(config, initialSessionId);

        await using var statusTimer = new Timer(_ => _owner.UpdateStatusDisplay(config), null,
            FeatureFlagCatalog.GetTimeSpan("BridgeRunOrchestrator.Duration2Ms"), FeatureFlagCatalog.GetTimeSpan("BridgeRunOrchestrator.Duration3Ms"));

        // 12. 启动主循环
        _owner.Run.LoopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _owner.Run.LoopTask = _owner.RunBridgeLoopAsync(config, initialSessionId, _owner.Run.LoopCts.Token);
        try {
            await (_owner.Run.LoopTask ?? Task.CompletedTask).ConfigureAwait(false);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            _owner.Services.Logger?.LogInformation("BridgeMain: loop cancelled");
        } catch (Exception ex) {
            _owner.Services.Logger?.LogError(ex, "BridgeMain: loop failed");
            return new BridgeMainResult { Error = $"Loop failed: {ex.Message}" };
        }

        return new BridgeMainResult { Completed = true };
    }

    private sealed record DirectRunContext(string BaseUrl, string AccessToken);

    private async Task<(DirectRunContext? Context, BridgeMainResult? Error)> ValidateDirectRunAsync(BridgeMainArgs args, CancellationToken ct) {
        // 1. 帮助检查
        if (args.Help) {
            return (null, new BridgeMainResult { HelpText = BridgeMainArgsParser.GetHelpText() });
        }
        // 2. 参数错误检查
        if (args.HasError) {
            return (null, new BridgeMainResult { Error = args.Error });
        }
        // 2.5 permissionMode 早期验证 — 对齐 TS 端: PERMISSION_MODES 校验
        if (_owner._deps.PermissionMode is not null) {
            if (!BridgeMain.ValidPermissionModes.Contains(_owner._deps.PermissionMode)) {
                return (null, new BridgeMainResult { Error = $"Invalid permission mode '{_owner._deps.PermissionMode}'. Valid modes: default, plan, auto-accept, bubble" });
            }
        }
        // 3. OAuth 认证 — 对齐 TS 端: if (!getBridgeAccessToken())
        var accessToken = _owner.GetValidAccessToken();
        if (accessToken is null) {
            _owner.Services.Logger?.LogDebug("BridgeMain: no access token — skipping");
            return (null, new BridgeMainResult { Error = "No access token available. Please login first." });
        }
        // 4. 首次远程确认 — 对齐 TS 端: remoteDialogSeen 检查 + readline y/n 对话框
        var remoteDialogSeen = _owner._deps.CheckRemoteDialogAccepted?.Invoke() ?? true;
        if (!remoteDialogSeen) {
            // 无对话框回调（非交互模式）: 直接拒绝
            if (_owner._deps.RemoteControlDialog is null) {
                _owner.Services.Logger?.LogDebug("BridgeMain: remote control not accepted — skipping");
                return (null, new BridgeMainResult { Error = "Remote control not accepted." });
            }
            // 对齐 TS 端: if (!getGlobalConfig().remoteDialogSeen) → 弹出 readline 对话框
            var accepted = await _owner._deps.RemoteControlDialog(ct).ConfigureAwait(false);
            // 无论用户回答什么，都保存 remoteDialogSeen=true 防止下次再问
            _owner._deps.MarkRemoteDialogSeen?.Invoke();
            if (!accepted) {
                _owner.Services.Logger?.LogDebug("BridgeMain: remote control declined by user");
                return (null, new BridgeMainResult { Error = "Remote control not accepted." });
            }
        }
        // 5. HTTPS 检查 — 对齐 TS 端: 非localhost必须HTTPS
        var baseUrl = _owner._deps.GetBaseUrl();
        var httpsError = BridgeMain.ValidateHttpsUrl(baseUrl);
        if (httpsError is not null) {
            _owner.Services.Logger?.LogDebug("BridgeMain: non-HTTPS URL — skipping");
            return (null, new BridgeMainResult { Error = httpsError });
        }
        return (new DirectRunContext(baseUrl, accessToken), null);
    }

    private async Task<(SessionId? SessionId, EnvironmentId? ReuseEnvironmentId)> ResolveResumeTargetAsync(BridgeMainArgs args, CancellationToken ct) {
        SessionId? resumeSessionId = null;
        EnvironmentId? reuseEnvironmentId = null;
        if (args.ContinueSession) {
            var found = await _owner._deps.PointerService.ReadAcrossWorktreesAsync(
                _owner._deps.WorkingDirectory, ct).ConfigureAwait(false);
            if (found is not null) {
                var (pointerWithAge, pointerDir) = found;
                resumeSessionId = pointerWithAge.Pointer.SessionId;
                reuseEnvironmentId = pointerWithAge.Pointer.EnvironmentId;
                _owner.Services.PointerManager.ResumePointerDir = pointerDir; // 记录指针来源目录 — 恢复失败时清除正确的指针
                var ageMin = Math.Round(pointerWithAge.AgeMs / 60_000.0);
                var ageStr = ageMin < 60 ? $"{ageMin}m" : $"{Math.Round(ageMin / 60.0)}h";
                var fromWt = pointerDir != _owner._deps.WorkingDirectory ? $" from worktree {pointerDir}" : "";
                _owner.Services.Logger?.LogInformation("BridgeMain: resuming session {SessionId} ({Age} ago){FromWt}",
                    resumeSessionId, ageStr, fromWt);
            } else {
                _owner.Services.Logger?.LogDebug("BridgeMain: --continue but no valid pointer found in this directory or its worktrees");
            }
        } else if (args.SessionId is not null) {
            resumeSessionId = args.SessionId;
            // 对齐 TS 端: getBridgeSession → reuseEnvironmentId
            // 通过 API 获取 session 的 environment_id，用于 idempotent 注册
            try {
                var envId = await _owner._deps.ApiClient.GetBridgeSessionEnvironmentIdAsync(
                    resumeSessionId.Value, ct).ConfigureAwait(false);
                if (envId is not null) {
                    reuseEnvironmentId = envId;
                    _owner.Services.Logger?.LogInformation("BridgeMain: resuming session {SessionId} on environment {EnvId}",
                        resumeSessionId, envId);
                } else {
                    _owner.Services.Logger?.LogDebug("BridgeMain: session {SessionId} has no environment_id, will register fresh", resumeSessionId);
                }
            } catch (Exception ex) {
                _owner.Services.Logger?.LogDebug(ex, "BridgeMain: getBridgeSession failed for {SessionId} (non-fatal)", resumeSessionId);
            }
        }
        return (resumeSessionId, reuseEnvironmentId);
    }

    private async Task<(BridgeSpawnMode? Mode, BridgeSpawnModeSource Source)> ResolveSpawnModeAsync(
        BridgeMainArgs args, SessionId? resumeSessionId, CancellationToken ct) {
        // 7. Spawn 模式选择 — 对齐 TS 端: spawnMode + spawnModeSource 优先级链
        // 优先级: resume > flag > saved > gate_default
        // 对齐 TS 端: GrowthBook gate tengu_ccr_bridge_multi_session
        var multiSessionEnabled = _owner._deps.IsMultiSessionSpawnEnabled?.Invoke() ?? false;
        var effectiveSpawnMode = args.SpawnMode;
        var spawnModeSource = BridgeSpawnModeSource.GateDefault; // 默认兜底

        if (resumeSessionId is not null) {
            // 优先级1: resume — 恢复会话强制 single-session
            effectiveSpawnMode = BridgeSpawnMode.SingleSession;
            spawnModeSource = BridgeSpawnModeSource.Resume;
        } else if (args.SpawnMode is not null) {
            // 优先级2: flag — 用户通过命令行参数显式指定
            spawnModeSource = BridgeSpawnModeSource.Flag;
        } else if (_owner._deps.GetSavedSpawnMode is not null && multiSessionEnabled) {
            // 优先级3: saved — 对齐 TS 端: gate 关闭时不加载已保存偏好
            // 原因: GrowthBook 回滚时，已保存的偏好不应悄悄重新启用多会话行为
            var savedMode = _owner._deps.GetSavedSpawnMode();
            if (savedMode is not null) {
                effectiveSpawnMode = savedMode;
                spawnModeSource = BridgeSpawnModeSource.Saved;
            }
        }

        // 首次运行对话框 — 对齐 TS 端: multiSessionEnabled && !savedSpawnMode && worktreeAvailable && ...
        if (multiSessionEnabled &&
            spawnModeSource == BridgeSpawnModeSource.GateDefault &&
            args.SpawnMode is null &&
            resumeSessionId is null &&
            _owner._deps.SpawnModeDialog is not null &&
            _owner._deps.IsWorktreeAvailable?.Invoke() == true) {
            var chosenMode = await _owner._deps.SpawnModeDialog(ct).ConfigureAwait(false);
            effectiveSpawnMode = chosenMode;
            // 对话框选择后保存偏好 — 来源仍为 gate_default（对话框是默认路径的一部分）
            _owner._deps.SaveSpawnModePreference?.Invoke(chosenMode);
            _owner.Services.Logger?.LogInformation("BridgeMain: spawn mode chosen via dialog: {Mode}", chosenMode.ToValue());
        }
        return (effectiveSpawnMode, spawnModeSource);
    }

    private async Task<(BridgeConfig? Config, BridgeMainResult? Error)> BuildAndRegisterConfigAsync(
        BridgeMainArgs args, string baseUrl, EnvironmentId? reuseEnvironmentId,
        BridgeSpawnMode? effectiveSpawnMode, BridgeSpawnModeSource spawnModeSource, bool isResuming, CancellationToken ct) {
        // 8. 构建 BridgeConfig — 对齐 TS 端 config 构建
        var config = _owner.BuildConfig(args, baseUrl, reuseEnvironmentId, effectiveSpawnMode, isResuming, spawnModeSource);
        // 8. 环境注册 — 对齐 TS 端: api.registerBridgeEnvironment(config)
        try {
            await _owner.RegisterEnvironmentAsync(config, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            return (null, _owner.HandleRegistrationError(ex));
        }
        _owner.Services.Logger?.LogInformation("BridgeMain: environment registered, ID={EnvId}", _owner.EnvironmentId);
        // 对齐 TS 端: logEvent("tengu_bridge_started", {...})
        _owner.TelemetryCount("tengu_bridge_started", new Dictionary<string, string> {
            ["max_sessions"] = (args.Capacity ?? (effectiveSpawnMode == BridgeSpawnMode.SingleSession ? 1 : 5)).ToString(),
            ["has_debug_file"] = (args.DebugFile is not null).ToString(),
            ["sandbox"] = args.Sandbox.ToString(),
            ["debuglog"] = args.DebugLog.ToString(),
            ["heartbeat_interval_ms"] = (_owner._deps.PollConfig?.HeartbeatIntervalMs ?? 30000).ToString(),
            ["spawn_mode"] = effectiveSpawnMode?.ToValue() ?? "single-session",
            ["spawn_mode_source"] = spawnModeSource.ToValue(),
            ["worktree_available"] = (_owner._deps.IsWorktreeAvailable?.Invoke() ?? false).ToString(),
        });
        return (config, null);
    }

    private async Task<SessionId?> CreateInitialSessionIfNeededAsync(
        SessionId? resumeSessionId, BridgeMainArgs args, BridgeConfig config, CancellationToken ct) {
        // 9.5 创建初始会话 — 对齐 TS 端: createBridgeSession
        // preCreateSession 且非 KAIROS 恢复模式时，预创建一个会话
        if (resumeSessionId is not null) {
            return resumeSessionId;
        }
        var createdSessionId = await _owner.TryCreateInitialSessionAsync(args.Name, _owner._deps.PermissionMode, config, ct).ConfigureAwait(false);
        return createdSessionId is null ? null : SessionId.From(createdSessionId);
    }

    private void SetupRuntimeHelpers(BridgeConfig config, SessionId? initialSessionId) {
        // 10. 注册键盘监听 — 对齐 TS 端: process.stdin.setRawMode(true) + on('data', onStdinData)
        if (_owner._deps.RegisterKeyboardListener is not null) {
            _owner._deps.RegisterKeyboardListener(_owner.OnKeyboardInputAsync);
        }
        // 10.5 创建 Token 刷新调度器 — 对齐 TS 端 createTokenRefreshScheduler + v1/v2 分支
        // v2 会话: reconnectSession 触发服务端重新派发（CC-1263）
        // v1 会话: 直接 updateAccessToken 传递 OAuth token 给子进程
        if (_owner._deps.GetAccessToken is not null) {
            _owner.Run.TokenRefresh = new BridgeTokenRefreshScheduler(
                new TokenRefreshOptions {
                    GetAccessToken = _owner._deps.GetAccessToken,
                    OnRefresh = (sessionId, oauthToken) => {
                        var typedSessionId = SessionId.From(sessionId);
                        if (_owner.Services.Tracker.Sessions.IsV2(typedSessionId)) {
                            // 对齐 TS 端: v2 会话通过 reconnectSession 刷新 — 服务端重新派发带新 JWT 的工作项
                            // 对齐 TS 端: 双 ID 尝试 — 先 compatId(session_*), 失败再 infraId(cse_*)
                            _owner.Services.Logger?.LogDebug("BridgeMain: refreshing v2 session {SessionId} via reconnectSession", sessionId);
                            _owner.ReconnectV2SessionFireAndForget(typedSessionId);
                        } else {
                            // 对齐 TS 端: v1 会话直接更新 OAuth token
                            _owner.UpdateV1SessionTokenFireAndForget(typedSessionId, oauthToken);
                        }
                    },
                    Label = "bridge",
                    Logger = _owner.Services.Logger,
                });
        } else {
            _owner.Run.TokenRefresh = _owner._deps.TokenRefreshScheduler; // 回退到外部注入的 scheduler
        }
        // 10.8 Logger 初始化调用 — 对齐 TS 端 printBanner/setRepoInfo/setAttached
        _owner._deps.BridgeLogger?.PrintBanner(config, _owner.GetEnvironmentId());
        _owner._deps.BridgeLogger?.UpdateSessionCount(0, config.MaxSessions, config.SpawnMode);
        if (initialSessionId is not null) {
            var compatId = _owner.GetCompatId(initialSessionId.Value);
            _owner._deps.BridgeLogger?.SetAttached(SessionId.From(compatId.Value));
        }
        if (config.GitRepoUrl is not null || config.Branch is not null) {
            var repoName = BridgeMain.ExtractRepoName(config.GitRepoUrl, _owner._deps.WorkingDirectory);
            _owner._deps.BridgeLogger?.SetRepoInfo(repoName, config.Branch ?? "");
        }
    }

    /// <summary>
    /// Headless 模式启动 — 对齐 TS 端 runBridgeHeadless()
    /// 守护进程入口：无 TUI、无交互、无 readline
    /// 配置性错误抛出 BridgeHeadlessPermanentError（supervisor 停放 worker）
    /// 瞬态错误抛出普通 Exception（supervisor 重试）
    /// </summary>
    public async Task RunHeadlessAsync(BridgeHeadlessOpts opts, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(opts);
        var (accessToken, baseUrl, ingressUrl) = ValidateHeadlessPrerequisites(opts);
        var config = BuildHeadlessConfig(opts, baseUrl, ingressUrl);
        // ===== 环境注册 — 对齐 TS 端 api.registerBridgeEnvironment(config) =====
        try {
            await _owner.RegisterEnvironmentAsync(config, ct).ConfigureAwait(false);
        } catch (InvalidOperationException) {
            throw; // null response — 透传
        } catch (Exception ex) {
            throw new InvalidOperationException($"Registration failed: {ex.Message}", ex);
        }
        _owner.Services.Logger?.LogInformation("BridgeMain(headless): environment registered, ID={EnvId}", _owner.EnvironmentId);
        SessionId? initialSessionId = null;
        if (opts.CreateSessionOnStart) {
            var createdSessionId = await _owner.TryCreateInitialSessionAsync(opts.Name, opts.PermissionMode, config, ct).ConfigureAwait(false);
            initialSessionId = createdSessionId is null ? null : SessionId.From(createdSessionId);
        }
        _owner._deps.BridgeLogger?.PrintBanner(config, _owner.GetEnvironmentId());
        _owner.Run.LoopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _owner.Run.LoopTask = _owner.RunBridgeLoopAsync(config, initialSessionId, _owner.Run.LoopCts.Token);
        await RunHeadlessLoopAsync(opts, accessToken, ct).ConfigureAwait(false);
    }

    private static (string AccessToken, string BaseUrl, string IngressUrl) ValidateHeadlessPrerequisites(BridgeHeadlessOpts opts) {
        if (opts.CheckWorkspaceTrusted is not null && !opts.CheckWorkspaceTrusted()) {
            throw new BridgeHeadlessPermanentError(
                $"Workspace not trusted: {opts.Dir}. Run '{BrandConstants.CliCommandName}' in that directory first to accept the trust dialog.");
        }
        var accessToken = opts.GetAccessToken();
        if (string.IsNullOrEmpty(accessToken)) {
            throw new InvalidOperationException("No access token available. AuthManager may provide one in the next cycle.");
        }
        var baseUrl = opts.GetBaseUrl();
        var httpsError = BridgeMain.ValidateHttpsUrl(baseUrl);
        if (httpsError is not null) {
            throw new BridgeHeadlessPermanentError("Remote Control base URL uses HTTP. Only HTTPS or localhost HTTP is allowed.");
        }
        if (opts.SpawnMode == BridgeSpawnMode.Worktree) {
            var hasGitRepo = opts.CheckGitRepoExists?.Invoke(opts.Dir) ?? false;
            var hasWorktreeHooks = opts.CheckWorktreeCreateHooks?.Invoke() ?? false;
            if (!hasGitRepo && !hasWorktreeHooks) {
                throw new BridgeHeadlessPermanentError(
                    $"Worktree mode requires a git repository or WorktreeCreate hooks. Directory {opts.Dir} has neither.");
            }
        }
        var headlessSessionIngressUrl = baseUrl;
        var userType = Environment.GetEnvironmentVariable("USER_TYPE");
        var ingressOverride = Environment.GetEnvironmentVariable(JccEnvVar.BridgeSessionIngressUrl.ToValue());
        if (!string.IsNullOrEmpty(ingressOverride) && string.Equals(userType, "ant", StringComparison.OrdinalIgnoreCase))
            headlessSessionIngressUrl = ingressOverride;
        return (accessToken, baseUrl, headlessSessionIngressUrl);
    }

    private BridgeConfig BuildHeadlessConfig(BridgeHeadlessOpts opts, string baseUrl, string ingressUrl) => new() {
        Dir = opts.Dir,
        MachineName = Environment.MachineName,
        Branch = _owner._deps.GitBranch ?? "main",
        GitRepoUrl = _owner._deps.GitRepoUrl,
        MaxSessions = opts.Capacity,
        SpawnMode = opts.SpawnMode,
        DebugLog = false,
        Sandbox = opts.Sandbox,
        BridgeId = BridgeId.From(Guid.NewGuid().ToString()),
        WorkerType = "bridge",
        ApiBaseUrl = baseUrl,
        SessionIngressUrl = ingressUrl,
        DebugFile = null,
        SessionTimeoutMs = opts.SessionTimeoutMs,
    };

    private async Task RunHeadlessLoopAsync(BridgeHeadlessOpts opts, string accessToken, CancellationToken ct) {
        try {
            await (_owner.Run.LoopTask ?? Task.CompletedTask).ConfigureAwait(false);
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            _owner.Services.Logger?.LogInformation("BridgeMain(headless): loop cancelled");
        } catch (BridgeHeadlessPermanentError) {
            throw;
        } catch (BridgeFatalError ex) {
            if (ex.StatusCode == 401 && opts.OnAuth401 is not null) {
                var refreshed = await opts.OnAuth401(accessToken).ConfigureAwait(false);
                if (!refreshed) throw new InvalidOperationException($"Auth refresh failed: {ex.Message}", ex);
                return;
            }
            throw new InvalidOperationException($"Bridge fatal error: {ex.Message}", ex);
        } catch (Exception ex) {
            throw new InvalidOperationException($"Loop failed: {ex.Message}", ex);
        }
    }

}
