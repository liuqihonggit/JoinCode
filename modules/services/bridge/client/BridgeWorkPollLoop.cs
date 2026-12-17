namespace Core.Bridge;

/// <summary>
/// Bridge 工作轮询循环 — 对齐 TS 端 startWorkPollLoop
/// 实现: 注册环境 → 轮询工作 → 确认工作 → 连接传输 → 心跳保活 → 拆卸清理
/// </summary>
public sealed class BridgeWorkPollLoop : ServiceEntity {


    // 环境状态

    // 去重集合 — 对齐 TS 端 BoundedUUIDSet(2000)

    // 错误追踪

    // 对齐 TS 端: POLL_ERROR_GIVE_UP_MS (15分钟)
    private readonly BridgePollDependencies _deps;
    private readonly BridgePollRunState _run;

    private static readonly TimeSpan PollErrorGiveUp = FeatureFlagCatalog.GetTimeSpan("BridgeWorkPollLoop.PollErrorGiveUpMs");

    // 传输代次 — 对齐 TS 端 v2Generation，防止并发 handshake 竞态

    /// <summary>获取轮询循环是否正在运行</summary>
    public bool IsRunning => _run.IsRunning != 0;

    /// <summary>当前已注册的 Bridge 环境标识</summary>
    public string? CurrentEnvironmentId => _run.EnvironmentId;

    /// <summary>当前工作项关联的会话标识</summary>
    public string? CurrentSessionId => _run.CurrentSessionId;

    /// <summary>当前正在处理的工作项标识</summary>
    public string? CurrentWorkId => _run.CurrentWorkId;

    /// <summary>当前活跃的桥传输实例</summary>
    public IReplBridgeTransport? CurrentTransport => _run.CurrentTransport;

    /// <summary>收到工作项时触发 — 对齐 TS 端 onWorkReceived</summary>
    public event EventHandler<BridgeWorkReceivedEventArgs>? WorkReceived;

    /// <summary>轮询状态变更时触发（registered/working/error/stopped）</summary>
    public event EventHandler<BridgePollStateEventArgs>? StateChanged;

    /// <summary>致命错误时触发，调用方应停止循环并清理资源</summary>
    public event EventHandler<BridgePollErrorEventArgs>? FatalError;

    /// <summary>
    /// 心跳致命错误事件 — 对齐 TS 端 onHeartbeatFatal
    /// JWT 过期 (401/403) 或工作项消失 (404/410) 时触发
    /// 调用方应关闭传输、清除工作状态、唤醒轮询循环
    /// </summary>
    public event EventHandler<BridgePollErrorEventArgs>? HeartbeatFatal;


    /// <summary>
    /// 构造 Bridge 工作轮询循环
    /// </summary>
    /// <param name="apiClient">Bridge API 客户端</param>
    /// <param name="options">轮询选项，为 null 时使用默认值</param>
    /// <param name="logger">可选日志记录器</param>
    /// <param name="capacityWake">容量唤醒服务，用于 at-capacity 心跳模式</param>
    /// <param name="clock">时钟服务，用于测试注入可控时间</param>
    /// <param name="networkService">网络连通性服务，用于网络可用性检测</param>
    public BridgeWorkPollLoop(
        BridgeApiClient apiClient,
        BridgeWorkPollOptions? options = null,
        ILogger? logger = null,
        CapacityWakeService? capacityWake = null,
        IClockService? clock = null,
        INetworkConnectivityService? networkService = null)
        : base(nameof(BridgeWorkPollLoop)) {
        var opts = options ?? new BridgeWorkPollOptions();
        _deps = new BridgePollDependencies {
            ApiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient)),
            Options = opts,
            Logger = logger,
            CapacityWake = capacityWake,
            Clock = clock ?? SystemClockService.Instance,
            NetworkService = networkService,
        };
        _run = new BridgePollRunState {
            RecentPostedUUIDs = new BoundedUUIDSet(opts.UuidDedupBufferSize),
            RecentInboundUUIDs = new BoundedUUIDSet(opts.UuidDedupBufferSize),
            LastErrorTime = DateTime.MinValue,
        };
    }

    /// <summary>
    /// 注册 Bridge 环境并启动轮询循环 — 对齐 TS 端 initBridgeCore
    /// </summary>
    public async Task<bool> StartAsync(
        BridgeEnvironmentRegistration registration,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(registration);

        if (Interlocked.Exchange(ref _run.IsRunning, 1) != 0) {
            _deps.Logger?.LogWarning("[BridgeWorkPollLoop] 已在运行");
            return false;
        }

        try {
            // 1. 注册 Bridge 环境
            var regResponse = await _deps.ApiClient.RegisterBridgeEnvironmentAsync(registration, ct).ConfigureAwait(false);
            if (regResponse is null) {
                _deps.Logger?.LogError("[BridgeWorkPollLoop] 注册环境失败");
                Interlocked.Exchange(ref _run.IsRunning, 0);
                return false;
            }

            _run.EnvironmentId = regResponse.EnvironmentId;
            _run.EnvironmentSecret = regResponse.BridgeId; // TS 端: environment_secret
            _deps.Logger?.LogInformation("[BridgeWorkPollLoop] 环境已注册: {EnvId}", _run.EnvironmentId);

            // 2. 启动轮询循环
            _run.LoopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _run.LoopTask = RunPollLoopAsync(_run.LoopCts.Token);

            StateChanged?.Invoke(this, new BridgePollStateEventArgs("registered"));
            return true;
        } catch (BridgeFatalError ex) {
            _deps.Logger?.LogError(ex, "[BridgeWorkPollLoop] 注册环境致命错误: {Message}", ex.Message);
            Interlocked.Exchange(ref _run.IsRunning, 0);
            FatalError?.Invoke(this, new BridgePollErrorEventArgs(ex, "registration_fatal"));
            return false;
        } catch (Exception ex) {
            _deps.Logger?.LogError(ex, "[BridgeWorkPollLoop] 注册环境失败");
            Interlocked.Exchange(ref _run.IsRunning, 0);
            return false;
        }
    }

    /// <summary>
    /// 使用已有环境凭证启动轮询循环 — 对齐 TS 端 initBridgeCore v1 路径
    /// 环境已在外部注册，直接使用 environmentId + environmentSecret 开始轮询
    /// </summary>
    public bool StartWithExistingEnvironment(
        string environmentId,
        string environmentSecret,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(environmentId);

        if (Interlocked.Exchange(ref _run.IsRunning, 1) != 0) {
            _deps.Logger?.LogWarning("[BridgeWorkPollLoop] 已在运行");
            return false;
        }

        _run.EnvironmentId = environmentId;
        _run.EnvironmentSecret = environmentSecret;
        _deps.Logger?.LogInformation("[BridgeWorkPollLoop] 使用已有环境: {EnvId}", _run.EnvironmentId);

        // 启动轮询循环
        _run.LoopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _run.LoopTask = RunPollLoopAsync(_run.LoopCts.Token);

        StateChanged?.Invoke(this, new BridgePollStateEventArgs("registered"));
        return true;
    }

    /// <summary>
    /// 停止轮询循环并清理 — 对齐 TS 端 teardown 序列
    /// stopWork → archiveSession → close transport → deregisterEnvironment
    /// </summary>
    public async Task StopAsync(CancellationToken ct = default) {
        if (Interlocked.Exchange(ref _run.IsRunning, 0) == 0) {
            return;
        }

        _deps.Logger?.LogInformation("[BridgeWorkPollLoop] 停止轮询循环...");

        // 1. 取消轮询循环
        await CancelLoopAsync().ConfigureAwait(false);

        // 2. 捕获序列号
        var lastSeq = _run.CurrentTransport?.GetLastSequenceNum() ?? 0;

        // 3. 停止工作
        await StopCurrentWorkAsync(ct).ConfigureAwait(false);

        // 4. 归档会话
        await ArchiveCurrentSessionAsync(ct).ConfigureAwait(false);

        // 5. 关闭传输
        await CloseTransportAsync(ct).ConfigureAwait(false);

        // 6. 注销环境
        await DeregisterEnvironmentAsync(ct).ConfigureAwait(false);

        _run.CurrentWorkId = null;
        _run.CurrentSessionId = null;
        _run.EnvironmentId = null;

        StateChanged?.Invoke(this, new BridgePollStateEventArgs("stopped"));
        _deps.Logger?.LogInformation("[BridgeWorkPollLoop] 已停止");
    }

    private async Task CancelLoopAsync() {
        await (_run.LoopCts?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(false);

        if (_run.LoopTask is not null) {
            try {
                await _run.LoopTask.ConfigureAwait(false);
            } catch (OperationCanceledException) {
                _deps.Logger?.LogDebug("[BridgeWorkPollLoop] 轮询循环已取消");
            }
        }
    }

    private async Task StopCurrentWorkAsync(CancellationToken ct) {
        if (_run.EnvironmentId is null || _run.CurrentWorkId is null) return;

        try {
            await _deps.ApiClient.StopWorkAsync(_run.EnvironmentId, _run.CurrentWorkId, ct).ConfigureAwait(false);
            _deps.Logger?.LogInformation("[BridgeWorkPollLoop] 工作已停止");
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, "[BridgeWorkPollLoop] 停止工作失败");
        }
    }

    private async Task ArchiveCurrentSessionAsync(CancellationToken ct) {
        if (_run.CurrentSessionId is null) return;

        try {
            await _deps.ApiClient.ArchiveSessionAsync(_run.CurrentSessionId, ct).ConfigureAwait(false);
            _deps.Logger?.LogInformation("[BridgeWorkPollLoop] 会话已归档");
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, "[BridgeWorkPollLoop] 归档会话失败");
        }
    }

    private async Task CloseTransportAsync(CancellationToken ct) {
        if (_run.CurrentTransport is null) return;

        try {
            await _run.CurrentTransport.FlushAsync(ct).ConfigureAwait(false);
            await _run.CurrentTransport.DisposeAsync().ConfigureAwait(false);
            _run.CurrentTransport = null;
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, "[BridgeWorkPollLoop] 关闭传输失败");
        }
    }

    private async Task DeregisterEnvironmentAsync(CancellationToken ct) {
        if (_run.EnvironmentId is null) return;

        try {
            await _deps.ApiClient.DeregisterEnvironmentAsync(_run.EnvironmentId, ct).ConfigureAwait(false);
            _deps.Logger?.LogInformation("[BridgeWorkPollLoop] 环境已注销");
        } catch (Exception ex) {
            _deps.Logger?.LogWarning(ex, "[BridgeWorkPollLoop] 注销环境失败");
        }
    }

    /// <summary>
    /// 设置当前传输 — 外部调用方在收到工作后创建传输并设置
    /// </summary>
    public void SetTransport(IReplBridgeTransport transport) {
        var oldTransport = _run.CurrentTransport;
        _run.CurrentTransport = transport;
        Interlocked.Increment(ref _run.TransportGeneration);

        // 关闭旧传输
        if (oldTransport is not null) {
            try {
                // P1-4: 改用异步关闭+释放，消除 sync 方法中的 sync-over-async 阻塞
                // P1-4: DisposeAsync 置于 try/catch 内，防止旧传输释放异常成为未观察异常
                _ = FireAndForgetTask<Unit>.Run(async ct => {
                    try {
                        await oldTransport.DisposeAsync().ConfigureAwait(false);
                    } catch (Exception closeEx) { _deps.Logger?.LogWarning(closeEx, "[BridgeWorkPollLoop] 关闭旧传输失败"); }
                }, "bridge-poll-close-old-transport");
            } catch (Exception ex) {
                // 忽略旧传输关闭错误
                _deps.Logger?.LogWarning(ex, "[BridgeWorkPollLoop] 关闭旧传输失败（外部）");
            }
        }
    }

    /// <summary>
    /// 清除当前传输 — 工作完成或传输关闭时调用
    /// </summary>
    public void ClearTransport() {
        _run.CurrentTransport = null;
        _run.CurrentWorkId = null;
    }

    /// <summary>
    /// 唤醒轮询循环 — 对齐 TS 端 wakePollLoop
    /// 传输关闭后调用，使轮询循环从 at-capacity 心跳睡眠中醒来快速轮询
    /// </summary>
    public void Wake() {
        // 优先使用 CapacityWakeService 唤醒 — 对齐 TS 端 capacityWake.wake()
        _deps.CapacityWake?.WakeUp();
        // 备用: 取消当前等待以触发下一轮轮询
        _run.LoopCts?.CancelAfter(FeatureFlagCatalog.GetTimeSpan("BridgeWorkPollLoop.CancelAfterMs"));
    }

    #region 轮询循环

    /// <summary>
    /// 工作轮询循环 — 对齐 TS 端 startWorkPollLoop
    /// </summary>
    private async Task RunPollLoopAsync(CancellationToken ct) {
        _deps.Logger?.LogInformation("[BridgeWorkPollLoop] 轮询循环已启动");

        while (!ct.IsCancellationRequested && _run.IsRunning != 0) {
            try {
                if (_run.EnvironmentId is null) {
                    _deps.Logger?.LogWarning("[BridgeWorkPollLoop] 环境未注册，等待...");
                    await Task.Delay(_deps.Options.ErrorRetryBaseDelayMs, ct).ConfigureAwait(false);
                    continue;
                }

                // at-capacity 心跳模式 — 对齐 TS 端
                if (_run.CurrentTransport is not null && _run.CurrentWorkId is not null) {
                    await RunAtCapacityHeartbeatAsync(ct).ConfigureAwait(false);
                    continue;
                }

                // 轮询工作 — 对齐 TS 端: pollForWork(envId, envSecret, signal, pollConfig.reclaim_older_than_ms)
                var work = await _deps.ApiClient.PollForWorkAsync(_run.EnvironmentId, ct, _deps.Options.ReclaimOlderThanMs).ConfigureAwait(false);

                // 重置错误计数
                _run.ConsecutiveErrors = 0;
                _run.FirstErrorTime = null;

                if (work is null) {
                    // 无可用工作，空闲等待
                    var idleDelay = _deps.Options.IdlePollIntervalMs;
                    await Task.Delay(idleDelay, ct).ConfigureAwait(false);
                    continue;
                }

                // 处理工作项
                await HandleWorkItemAsync(work, ct).ConfigureAwait(false);
            } catch (BridgeFatalError ex) {
                _deps.Logger?.LogError(ex, "[BridgeWorkPollLoop] 致命错误: {Message}", ex.Message);
                FatalError?.Invoke(this, new BridgePollErrorEventArgs(ex, "poll_fatal"));

                // 404 = 环境丢失，尝试重注册
                if (ex.StatusCode == 404) {
                    await HandleEnvironmentLostAsync(ct).ConfigureAwait(false);
                    continue;
                }

                // 其他致命错误，停止循环
                break;
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                break;
            } catch (Exception ex) {
                _run.ConsecutiveErrors++;
                var now = _deps.Clock.GetUtcNow();

                // 对齐 TS 端: 系统休眠检测 — 如果上次错误间隔远超最大退避延迟，重置预算
                if (_run.LastErrorTime != DateTime.MinValue &&
                    (now - _run.LastErrorTime) > TimeSpan.FromMilliseconds(_deps.Options.ErrorRetryMaxDelayMs * 2)) {
                    _deps.Logger?.LogDebug("[BridgeWorkPollLoop] 检测到系统休眠，重置轮询错误预算");
                    _run.ConsecutiveErrors = 0;
                    _run.FirstErrorTime = null;
                }

                _run.LastErrorTime = now;

                // 对齐 TS 端: 首次错误记录时间
                if (_run.FirstErrorTime is null) {
                    _run.FirstErrorTime = now;
                }

                // 对齐 TS 端: 连续失败超过 15 分钟则放弃
                var elapsed = now - _run.FirstErrorTime;
                if (elapsed >= PollErrorGiveUp) {
                    _deps.Logger?.LogError("[BridgeWorkPollLoop] 轮询连续失败超过 {GiveUpMin} 分钟，放弃",
                        PollErrorGiveUp.TotalMinutes);
                    FatalError?.Invoke(this, new BridgePollErrorEventArgs(
                        new BridgeFatalError("Poll failures exceeded give-up threshold"), "poll_give_up"));
                    break;
                }

                var delay = CalculateErrorDelay(_run.ConsecutiveErrors);
                _deps.Logger?.LogWarning(ex,
                    "[BridgeWorkPollLoop] 轮询错误（第 {Count} 次，已持续 {Elapsed}s），{Delay}ms 后重试",
                    _run.ConsecutiveErrors, (int)elapsed.Value.TotalSeconds, delay);

                StateChanged?.Invoke(this, new BridgePollStateEventArgs("error"));

                try {
                    // 对齐 TS 端: 错误退避期间发送心跳，防止工作项租约过期
                    if (_run.EnvironmentId is not null && _run.CurrentWorkId is not null) {
                        try {
                            await _deps.ApiClient.HeartbeatWorkAsync(
                                _run.EnvironmentId, _run.CurrentWorkId, _run.CurrentIngressToken, ct).ConfigureAwait(false);
                        } catch (Exception ex2) {
                            // best-effort: 心跳失败不阻塞退避
                            _deps.Logger?.LogDebug(ex2, "[BridgeWorkPollLoop] 退避期间心跳失败");
                        }
                    }

                    await Task.Delay(delay, ct).ConfigureAwait(false);
                } catch (OperationCanceledException) {
                    break;
                }
            }
        }

        _deps.Logger?.LogInformation("[BridgeWorkPollLoop] 轮询循环已停止");
    }

    /// <summary>
    /// at-capacity 心跳模式 — 对齐 TS 端
    /// 当已有传输在工作时，定期发送心跳保持租约
    /// </summary>
    private async Task RunAtCapacityHeartbeatAsync(CancellationToken ct) {
        var atCapacityDeadline = _deps.Clock.GetUtcNow().AddMilliseconds(_deps.Options.AtCapacityPollIntervalMs);

        while (!ct.IsCancellationRequested && _run.IsRunning != 0 && _run.CurrentTransport is not null) {
            if (_deps.Clock.GetUtcNow() >= atCapacityDeadline) {
                // 到达 at-capacity 超时，回到外层 poll
                return;
            }

            try {
                // 发送工作心跳
                if (_run.EnvironmentId is not null && _run.CurrentWorkId is not null) {
                    var heartbeat = await _deps.ApiClient.HeartbeatWorkAsync(
                        _run.EnvironmentId, _run.CurrentWorkId, _run.CurrentIngressToken, ct).ConfigureAwait(false);

                    if (heartbeat is null) {
                        _deps.Logger?.LogWarning("[BridgeWorkPollLoop] 心跳返回 null，可能工作已过期");
                        ClearTransport();
                        return;
                    }
                }

                // 进程挂起检测 — 对齐 TS 端: overrun > 60s 视为挂起
                var sleepStart = _deps.Clock.GetUtcNowOffset().ToUnixTimeMilliseconds();
                // 使用 CapacityWake 等待唤醒 — 对齐 TS 端 sleepUntilCapacityWakes
                if (_deps.CapacityWake is not null) {
                    var woke = await _deps.CapacityWake.SleepUntilCapacityWakesAsync(
                        TimeSpan.FromMilliseconds(_deps.Options.HeartbeatIntervalMs), ct).ConfigureAwait(false);
                    if (!woke && ct.IsCancellationRequested)
                        return;
                    // 即使未唤醒(超时), 也继续心跳循环
                } else {
                    await Task.Delay(_deps.Options.HeartbeatIntervalMs, ct).ConfigureAwait(false);
                }
                var overrun = _deps.Clock.GetUtcNowOffset().ToUnixTimeMilliseconds() - sleepStart - _deps.Options.HeartbeatIntervalMs;
                if (overrun > 60_000) {
                    // 进程可能被挂起（合盖/VM暂停），强制快速轮询
                    _deps.Logger?.LogWarning("[BridgeWorkPollLoop] 检测到进程挂起 ({Overrun}ms)，强制快速轮询", overrun);
                    return;
                }
            } catch (BridgeFatalError ex) {
                _deps.Logger?.LogError(ex, "[BridgeWorkPollLoop] 心跳致命错误 (status={Status})", ex.StatusCode);

                // 对齐 TS 端 onHeartbeatFatal: 通知调用方清理工作状态
                HeartbeatFatal?.Invoke(this, new BridgePollErrorEventArgs(ex, "heartbeat_fatal"));
                ClearTransport();
                return;
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                return;
            } catch (Exception ex) {
                _deps.Logger?.LogWarning(ex, "[BridgeWorkPollLoop] 心跳失败");
                await Task.Delay(_deps.Options.HeartbeatIntervalMs, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 处理工作项 — 对齐 TS 端 onWorkReceived
    /// </summary>
    private async Task HandleWorkItemAsync(BridgeWorkItem work, CancellationToken ct) {
        _deps.Logger?.LogInformation(
            "[BridgeWorkPollLoop] 收到工作: WorkId={WorkId}, SessionId={SessionId}",
            work.WorkId, work.SessionId);

        // V1/V2 切换前确保网络可用(统一入口)
        await BridgeRuntimeGate.WaitForNetworkAsync(_deps.NetworkService, _deps.Logger, ct).ConfigureAwait(false);

        // 解码工作密钥 — 对齐 TS 端 decodeWorkSecret(work.secret)
        bool? secretUseCodeSessions = null;
        var ingressToken = work.SessionIngressToken;
        var apiBaseUrl = work.ApiBaseUrl;

        if (!string.IsNullOrEmpty(work.Secret)) {
            try {
                var secret = BridgeWorkSecretDecoder.DecodeWorkSecret(work.Secret);
                secretUseCodeSessions = secret.UseCodeSessions;
                ingressToken = secret.SessionIngressToken;
                apiBaseUrl = secret.ApiBaseUrl;
            } catch (Exception ex) {
                _deps.Logger?.LogWarning(ex, "[BridgeWorkPollLoop] 解码工作密钥失败");
                // 对齐 TS 端: 解码失败则 stopWork 防止毒消息重复投递
                if (_run.EnvironmentId is not null) {
                    try {
                        await _deps.ApiClient.StopWorkAsync(_run.EnvironmentId, work.WorkId, ct).ConfigureAwait(false);
                    } catch (Exception ex2) { _deps.Logger?.LogWarning(ex2, "[BridgeWorkPollLoop] 解码失败后停止工作失败"); }
                }
                return;
            }
        }

        // 统一 V1/V2 决策 — 对齐 TS 端 secret.use_code_sessions || CLAUDE_BRIDGE_USE_CCR_V2
        var useCcrV2 = BridgeRuntimeGate.ShouldUseCcrV2(secretUseCodeSessions);

        // 确认工作 — 对齐 TS 端 acknowledgeWork(envId, work.id, secret.session_ingress_token)
        if (_run.EnvironmentId is not null) {
            try {
                await _deps.ApiClient.AcknowledgeWorkAsync(
                    _run.EnvironmentId, work.WorkId, ingressToken, ct).ConfigureAwait(false);
            } catch (Exception ex) {
                _deps.Logger?.LogWarning(ex, "[BridgeWorkPollLoop] 确认工作失败");
            }
        }

        // 更新当前工作状态
        _run.CurrentWorkId = work.WorkId;
        _run.CurrentSessionId = work.SessionId;
        _run.CurrentIngressToken = ingressToken;

        // 通知外部调用方 — 由外部创建传输并设置
        WorkReceived?.Invoke(this, new BridgeWorkReceivedEventArgs(
            work.SessionId,
            ingressToken,
            work.WorkId,
            work.SdkUrl,
            apiBaseUrl,
            useCcrV2));

        StateChanged?.Invoke(this, new BridgePollStateEventArgs("working"));
    }

    /// <summary>
    /// 环境丢失处理 — 对齐 TS 端 onEnvironmentLost
    /// 尝试重新注册环境（最多3次）
    /// </summary>
    private async Task HandleEnvironmentLostAsync(CancellationToken ct) {
        _run.EnvironmentRecreations++;

        if (_run.EnvironmentRecreations > _deps.Options.MaxEnvironmentRecreations) {
            _deps.Logger?.LogError("[BridgeWorkPollLoop] 环境重建次数耗尽");
            FatalError?.Invoke(this, new BridgePollErrorEventArgs(
                new BridgeFatalError("Environment recreation limit exceeded"), "env_lost"));
            return;
        }

        _deps.Logger?.LogWarning(
            "[BridgeWorkPollLoop] 环境丢失，尝试重注册（第 {Count} 次）",
            _run.EnvironmentRecreations);

        try {
            var registration = new BridgeEnvironmentRegistration {
                BridgeId = Guid.NewGuid().ToString("N"),
                MaxSessions = 1
            };

            var regResponse = await _deps.ApiClient.RegisterBridgeEnvironmentAsync(registration, ct).ConfigureAwait(false);
            if (regResponse is not null) {
                _run.EnvironmentId = regResponse.EnvironmentId;
                _run.EnvironmentSecret = regResponse.BridgeId;
                _deps.Logger?.LogInformation("[BridgeWorkPollLoop] 环境重注册成功: {EnvId}", _run.EnvironmentId);
            }
        } catch (Exception ex) {
            _deps.Logger?.LogError(ex, "[BridgeWorkPollLoop] 环境重注册失败");
        }
    }

    /// <summary>
    /// 计算错误退避延迟 — 对齐 TS 端指数退避
    /// </summary>
    private int CalculateErrorDelay(int attempt) {
        var baseDelay = _deps.Options.ErrorRetryBaseDelayMs;
        var maxDelay = _deps.Options.ErrorRetryMaxDelayMs;
        var delay = (int)Math.Min(baseDelay * Math.Pow(2, attempt - 1), maxDelay);
        var jitter = Random.Shared.Next(0, (int)(delay * 0.1));
        return delay + jitter;
    }

    #endregion

    /// <summary>
    /// 异步释放资源 — 停止轮询、释放传输和去重集合
    /// </summary>
    public override async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _run.AsyncDisposed, 1) != 0) {
            return;
        }

        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _run.LoopCts?.Dispose();
        _run.LoopCts = null;
        await _run.RecentPostedUUIDs.DisposeAsync().ConfigureAwait(false);
        await _run.RecentInboundUUIDs.DisposeAsync().ConfigureAwait(false);
        Dispose();
    }
}

/// <summary>
/// 工作轮询选项 — 对齐 TS 端 getPollIntervalConfig
/// </summary>
public sealed class BridgeWorkPollOptions {
    /// <summary>空闲轮询间隔（毫秒）</summary>
    public int IdlePollIntervalMs { get; init; } = FeatureFlagCatalog.GetInt("BridgeWorkPollOptions.IdlePollIntervalMs"); // yaml默认 5000

    /// <summary>at-capacity 轮询间隔（毫秒）</summary>
    public int AtCapacityPollIntervalMs { get; init; } = FeatureFlagCatalog.GetInt("BridgeWorkPollOptions.AtCapacityPollIntervalMs"); // yaml默认 30000

    /// <summary>心跳间隔（毫秒）</summary>
    public int HeartbeatIntervalMs { get; init; } = FeatureFlagCatalog.GetInt("BridgeWorkPollOptions.HeartbeatIntervalMs"); // yaml默认 20000

    /// <summary>错误重试基础延迟（毫秒）</summary>
    public int ErrorRetryBaseDelayMs { get; init; } = FeatureFlagCatalog.GetInt("BridgeWorkPollOptions.ErrorRetryBaseDelayMs"); // yaml默认 2000

    /// <summary>错误重试最大延迟（毫秒）</summary>
    public int ErrorRetryMaxDelayMs { get; init; } = FeatureFlagCatalog.GetInt("BridgeWorkPollOptions.ErrorRetryMaxDelayMs"); // yaml默认 60000

    /// <summary>最大环境重建次数</summary>
    public int MaxEnvironmentRecreations { get; init; } = FeatureFlagCatalog.GetInt("BridgeWorkPollOptions.MaxEnvironmentRecreations"); // yaml默认 3

    /// <summary>UUID 去重缓冲区大小</summary>
    public int UuidDedupBufferSize { get; init; } = FeatureFlagCatalog.GetInt("BridgeWorkPollOptions.UuidDedupBufferSize"); // yaml默认 2000

    /// <summary>
    /// 回收超时未确认工作项的阈值（毫秒）— 对齐 TS 端 reclaim_older_than_ms
    /// 默认 5000ms，与服务端 DEFAULT_RECLAIM_OLDER_THAN_MS 匹配
    /// </summary>
    public int ReclaimOlderThanMs { get; init; } = FeatureFlagCatalog.GetInt("BridgeWorkPollOptions.ReclaimOlderThanMs"); // yaml默认 5000
}

#region 事件参数

/// <summary>
/// 收到工作项事件参数 — 对齐 TS 端 onWorkReceived 回调参数
/// </summary>
public sealed class BridgeWorkReceivedEventArgs : EventArgs {
    /// <summary>会话标识</summary>
    public string SessionId { get; }

    /// <summary>会话入口令牌</summary>
    public string? IngressToken { get; }

    /// <summary>工作项标识</summary>
    public string WorkId { get; }

    /// <summary>SDK URL</summary>
    public string? SdkUrl { get; }

    /// <summary>API 基础 URL</summary>
    public string? ApiBaseUrl { get; }

    /// <summary>
    /// 服务器是否指示使用 CCR v2 — 对齐 TS 端 serverUseCcrV2
    /// 来自工作密钥的 secret.use_code_sessions 字段
    /// </summary>
    public bool UseCcrV2 { get; }

    /// <summary>
    /// 构造工作项事件参数
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="ingressToken">会话入口令牌</param>
    /// <param name="workId">工作项标识</param>
    /// <param name="sdkUrl">SDK URL</param>
    /// <param name="apiBaseUrl">API 基础 URL</param>
    /// <param name="useCcrV2">是否使用 CCR v2 协议</param>
    public BridgeWorkReceivedEventArgs(
        string sessionId,
        string? ingressToken,
        string workId,
        string? sdkUrl,
        string? apiBaseUrl,
        bool useCcrV2 = false) {
        SessionId = sessionId;
        IngressToken = ingressToken;
        WorkId = workId;
        SdkUrl = sdkUrl;
        ApiBaseUrl = apiBaseUrl;
        UseCcrV2 = useCcrV2;
    }
}

/// <summary>
/// 轮询状态变更事件参数 — 状态值: registered/working/error/stopped
/// </summary>
public sealed class BridgePollStateEventArgs : EventArgs {
    /// <summary>当前轮询状态字符串</summary>
    public string State { get; }

    /// <summary>
    /// 构造状态变更事件参数
    /// </summary>
    /// <param name="state">状态字符串</param>
    public BridgePollStateEventArgs(string state) {
        State = state;
    }
}

/// <summary>
/// 轮询错误事件参数 — 携带异常对象和错误类型标识
/// </summary>
public sealed class BridgePollErrorEventArgs : EventArgs {
    /// <summary>触发的异常对象</summary>
    public Exception Exception { get; }

    /// <summary>错误类型标识（如 poll_fatal/heartbeat_fatal/env_lost/poll_give_up）</summary>
    public string ErrorType { get; }

    /// <summary>
    /// 构造错误事件参数
    /// </summary>
    /// <param name="exception">异常对象</param>
    /// <param name="errorType">错误类型标识</param>
    public BridgePollErrorEventArgs(Exception exception, string errorType) {
        Exception = exception;
        ErrorType = errorType;
    }
}

#endregion