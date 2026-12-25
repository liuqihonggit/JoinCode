namespace Core.Security.Sandbox;


/// <summary>
/// 沙箱管理器 — 管理多个沙箱提供器,提供沙箱进入/退出/切换/降级/执行等生命周期能力
/// </summary>
public sealed partial class SandboxManager : ServiceEntity, ISandboxManager, IDisposable {
    private const long AutoStopGraceFallbackMs = 60000;

    /// <summary>
    /// 读取经 <see cref="TimeParameterGuard"/> 校验的超时宽限期（TASK366 / TASK367）：
    /// 负数/超限回退安全默认值并登记错误提示 AI，避免负值让 <c>Task.Delay</c> 直接抛异常而失去兜底。
    /// 每次起算时读取，保证运行期参数语义与测试环境变量覆盖一致。
    /// </summary>
    private static TimeSpan ResolveAutoStopGrace() => TimeParameterGuard.DurationMs(
        "SandboxTimeoutGuard.AutoStopGraceMs",
        FeatureFlagCatalog.GetLong("SandboxTimeoutGuard.AutoStopGraceMs"),
        AutoStopGraceFallbackMs);

    private volatile ImmutableHamT<SandboxType, ISandboxProvider> _providers = ImmutableHamT<SandboxType, ISandboxProvider>.Empty;
    private readonly SandboxLifecycleActor _lifecycleActor;
    private readonly ILogger<SandboxManager>? _logger;
    private readonly IFileSystem _fs;
    private readonly SandboxIpcClient? _ipcClient;
    private volatile ImmutableHamT<ExecutionId, SandboxActiveExecution> _activeExecutions = ImmutableHamT<ExecutionId, SandboxActiveExecution>.Empty;
    private volatile ImmutableHamT<SandboxId, ISandboxProvider> _sandboxToProvider = ImmutableHamT<SandboxId, ISandboxProvider>.Empty;
    private readonly SandboxType[] _fallbackOrder;

    /// <summary>
    /// 初始化沙箱管理器实例
    /// </summary>
    public SandboxManager(
        IEnumerable<ISandboxProvider> providers,
        IFileSystem fs,
        SandboxIpcClient? ipcClient = null,
        ILogger<SandboxManager>? logger = null,
        JoinCode.Abstractions.Composition.IProfileManager? profiles = null) {
        _fs = fs;
        _ipcClient = ipcClient;
        _logger = logger;
        _providers = providers
            .Where(p => p.IsAvailable)
            .ToImmutableHamT(p => p.SandboxType, p => p);

        _fallbackOrder = BuildFallbackOrder(providers, profiles);
        _lifecycleActor = new SandboxLifecycleActor(_providers, _fallbackOrder, _logger);

        _logger?.LogInformation("[SandboxManager] 可用沙箱类型: {Types}", string.Join(", ", _providers.Keys.Select(k => k.ToValue())));
        var grace = ResolveAutoStopGrace();
        var guardErrors = TimeParameterGuard.GetErrors().Where(static e => e.Contains("SandboxTimeoutGuard", StringComparison.Ordinal)).ToArray();
        if (guardErrors.Length > 0)
            Diag.WriteLine($"[SANDBOX-TIMEOUT-GUARD] 参数非法已回退默认值：{string.Join("；", guardErrors)}");
        Diag.WriteLine($"[SANDBOX-TIMEOUT-GUARD] master={JccFeatureFlags.SandboxTimeoutGuardEnabled} autoStop={JccFeatureFlags.SandboxTimeoutAutoStopEnabled} graceMs={grace.TotalMilliseconds:0}");
    }

    /// <summary>沙箱提供器链在 profile 中的消费点 ID（contract: provider）。</summary>
    public const string ConsumerId = "sandbox-providers";

    /// <summary>
    /// 构建降级顺序 — profile 的 sandbox-providers 消费点（priority 降序）为唯一来源；
    /// profile 缺失时退回按操作系统的默认顺序（Linux 优先 bubblewrap，其余平台 process）。
    /// </summary>
    private static SandboxType[] BuildFallbackOrder(
        IEnumerable<ISandboxProvider> providers,
        JoinCode.Abstractions.Composition.IProfileManager? profiles) {
        var all = providers as ISandboxProvider[] ?? providers.ToArray();
        var declared = profiles is not null
            && profiles.Current.Consumers.TryGetValue(ConsumerId, out var consumer)
            && consumer.Nodes.Count > 0;

        if (declared && profiles is not null) {
            // 用全量（含本平台不可用的实现）参与排序：declared 缺实现要 fail-closed，
            // 但「实现在、只是本平台不可用」属正常情况，不能因此阻断启动。
            // 真正的可用性过滤在消费侧完成（_providers 只收 IsAvailable，降级循环还会 ContainsKey 复查）。
            var ordered = JoinCode.Abstractions.Composition.NodeChainOrder
                .Order(all, profiles, ConsumerId, static p => p.GetType().Name, static _ => 0, "沙箱提供器")
                .Select(static p => p.SandboxType)
                .ToArray();
            Diag.WriteLine($"[ORDER] sandbox_providers(profile): {string.Join(" > ", ordered.Select(static t => t.ToValue()))}");
            return ordered;
        }

        SandboxType[] fallback = OperatingSystem.IsLinux()
            ? [SandboxType.Bubblewrap, SandboxType.Process, SandboxType.Soft]
            : [SandboxType.Process, SandboxType.Soft];
        Diag.WriteLine($"[ORDER] sandbox_providers(os-default): {string.Join(" > ", fallback.Select(static t => t.ToValue()))}");
        return fallback;
    }

    /// <summary>
    /// 运行时添加沙箱提供器 — 插件加载时调用(ADR 0098 万物皆插件)
    /// </summary>
    public bool AddProvider(ISandboxProvider provider) {
        ArgumentNullException.ThrowIfNull(provider);
        if (!provider.IsAvailable) return false;
        var current = _providers;
        if (current.ContainsKey(provider.SandboxType)) return false;
        while (true) {
            var updated = current.Add(provider.SandboxType, provider);
            if (Interlocked.CompareExchange(ref _providers, updated, current) == current) {
                _lifecycleActor.UpdateProviders(updated);
                _logger?.LogInformation("[SandboxManager] 插件注册沙箱类型: {Type}", provider.SandboxType.ToValue());
                return true;
            }
            current = _providers;
            if (current.ContainsKey(provider.SandboxType)) return false;
        }
    }

    /// <summary>
    /// 运行时移除沙箱提供器 — 插件卸载时调用
    /// </summary>
    public bool RemoveProvider(SandboxType type) {
        var current = _providers;
        while (current.ContainsKey(type)) {
            var updated = current.Remove(type);
            if (Interlocked.CompareExchange(ref _providers, updated, current) == current) {
                _lifecycleActor.UpdateProviders(updated);
                _logger?.LogInformation("[SandboxManager] 插件移除沙箱类型: {Type}", type.ToValue());
                return true;
            }
            current = _providers;
        }
        return false;
    }

    /// <inheritdoc/>
    public ISandboxProvider? ActiveProvider => _lifecycleActor.ActiveProvider;

    /// <inheritdoc/>
    public SandboxType ActiveSandboxType => _lifecycleActor.ActiveProvider?.SandboxType ?? SandboxType.None;

    /// <inheritdoc/>
    public bool IsInSandbox => _lifecycleActor.IsInSandbox;

    /// <inheritdoc/>
    public SandboxInfo? CurrentSandbox => _lifecycleActor.CurrentSandbox;

    /// <inheritdoc/>
    public SandboxId? CurrentSandboxId => _lifecycleActor.ActiveSandboxId;

    /// <inheritdoc/>
    public SandboxHealthState HealthState => _lifecycleActor.HealthState;

    /// <inheritdoc/>
    public bool CanWrapCommand => EnumerateWrappingProviders().Any();

    /// <inheritdoc/>
    public bool IsTypeAvailable(SandboxType type) => _providers.ContainsKey(type);

    /// <inheritdoc/>
    public SandboxType[] GetAvailableTypes() => _providers.Keys.ToArray();

    /// <inheritdoc/>
    public async Task<SandboxInfo> EnterSandboxAsync(SandboxOptions options, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(options);
        return await _lifecycleActor.EnterAsync(options, ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task ExitSandboxAsync(CancellationToken ct = default) {
        await _lifecycleActor.ExitAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task SwitchProviderAsync(SandboxType type, CancellationToken ct = default) {
        await _lifecycleActor.SwitchAsync(type, ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<SandboxDegradationResult> TryEnterWithFallbackAsync(SandboxOptions options, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(options);

        var targetType = options.Type;
        if (targetType == SandboxType.None) {
            targetType = SandboxType.Soft;
        }

        if (_providers.TryGetValue(targetType, out var directProvider)) {
            try {
                var info = await EnterSandboxAsync(options, ct).ConfigureAwait(false);
                return new SandboxDegradationResult {
                    RequestedType = targetType,
                    ActualType = info.Type,
                    WasDegraded = false,
                    Info = info,
                    Message = null
                };
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "[SandboxManager] 请求的沙箱类型 {Type} 创建失败，尝试降级", targetType.ToValue());
            }
        }

        foreach (var fallbackType in _fallbackOrder) {
            if (fallbackType == targetType || !_providers.ContainsKey(fallbackType)) {
                continue;
            }
            try {
                var fallbackOptions = new SandboxOptions {
                    Type = fallbackType,
                    RestrictFileSystem = options.RestrictFileSystem,
                    RestrictNetwork = options.RestrictNetwork,
                    AllowedPaths = options.AllowedPaths,
                    SandboxRoot = options.SandboxRoot
                };

                var info = await EnterSandboxAsync(fallbackOptions, ct).ConfigureAwait(false);
                _lifecycleActor.SetHealthState(SandboxHealthState.Fallback);

                return new SandboxDegradationResult {
                    RequestedType = targetType,
                    ActualType = info.Type,
                    WasDegraded = true,
                    Info = info,
                    Message = $"请求的沙箱类型 '{targetType.ToValue()}' 不可用或创建失败，已自动降级到 '{info.Type.ToValue()}'。降级后隔离级别较低，请注意安全风险。"
                };
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "[SandboxManager] 降级到 {Type} 也失败", fallbackType.ToValue());
            }
        }

        return new SandboxDegradationResult {
            RequestedType = targetType,
            ActualType = SandboxType.None,
            WasDegraded = true,
            Info = null,
            Message = $"所有沙箱类型均不可用。请求: {targetType.ToValue()}, 可用: {string.Join(", ", GetAvailableTypes().Select(t => t.ToValue()))}。当前无沙箱保护，请谨慎操作。"
        };
    }

    /// <inheritdoc/>
    public ISandboxProvider? GetProvider(SandboxType type) {
        return _providers.TryGetValue(type, out var provider) ? provider : null;
    }

    /// <inheritdoc/>
    public bool TryWrapCommandForSandbox(SandboxWrapRequest request, [NotNullWhen(true)] out SandboxWrappedCommand? wrapped) {
        ArgumentNullException.ThrowIfNull(request);
        wrapped = null;
        var attempted = new List<string>();

        foreach (var provider in EnumerateWrappingProviders()) {
            attempted.Add(provider.SandboxType.ToValue());
            try {
                if (provider.TryWrapCommand(request, out var candidate) && candidate is not null) {
                    wrapped = candidate;
                    _logger?.LogDebug("[SandboxManager] 逐命令包装: provider={Provider} cmd={Command}", provider.SandboxType.ToValue(), request.Command);
                    return true;
                }
                _logger?.LogWarning("[SANDBOX-CHAIN] 包装提供器 {Provider} 返回失败，尝试下一个", provider.SandboxType.ToValue());
            } catch (Exception ex) {
                _logger?.LogWarning(ex, "[SANDBOX-CHAIN] 包装提供器 {Provider} 抛出异常，尝试下一个", provider.SandboxType.ToValue());
            }
        }

        wrapped = null;
        _logger?.LogWarning(
            "[SANDBOX-CHAIN] 无可用逐命令包装 provider; 尝试: {Attempts}; 可用类型: {Available}",
            attempted.Count == 0 ? "(无满足真隔离且支持包装的 provider)" : string.Join(" > ", attempted),
            string.Join(", ", GetAvailableTypes().Select(static t => t.ToValue())));
        return false;
    }

    /// <summary>
    /// 枚举逐命令包装 provider — 活跃提供器优先，其余严格按 profile 降级顺序过滤
    /// 「真隔离 + 支持逐命令包装」；profile 未声明的额外 provider 按类型名追加到链尾并打点。
    /// </summary>
    private IEnumerable<ISandboxProvider> EnumerateWrappingProviders() {
        var seen = new HashSet<SandboxType>();
        var active = _lifecycleActor.ActiveProvider;
        if (active is not null) {
            seen.Add(active.SandboxType);
            if (active.Capabilities.HasRealIsolation() && active.SupportsCommandWrapping) {
                yield return active;
            }
        }

        foreach (var type in _fallbackOrder) {
            if (!seen.Add(type)) continue;
            if (_providers.TryGetValue(type, out var provider)
                && provider.Capabilities.HasRealIsolation()
                && provider.SupportsCommandWrapping) {
                yield return provider;
            }
        }

        foreach (var pair in _providers.OrderBy(static p => p.Key.ToValue(), StringComparer.Ordinal)) {
            if (!seen.Add(pair.Key)) continue;
            if (pair.Value.Capabilities.HasRealIsolation() && pair.Value.SupportsCommandWrapping) {
                Diag.WriteLine($"[SANDBOX-CHAIN] wrapping provider '{pair.Key.ToValue()}' 未在 profile 降级顺序中，追加到链尾");
                yield return pair.Value;
            }
        }
    }

    /// <inheritdoc/>
    public string ResolvePath(string path) {
        var activeProvider = _lifecycleActor.ActiveProvider;
        var activeSandboxId = _lifecycleActor.ActiveSandboxId;
        if (activeProvider is null || activeSandboxId is null) {
            return Path.GetFullPath(path);
        }

        return activeProvider.ResolvePath(path, activeSandboxId);
    }

    /// <inheritdoc/>
    public async Task<SandboxInfo> CreateSandboxAsync(SandboxType type, SandboxOptions options, CancellationToken ct = default) {
        var (provider, _) = ResolveProviderWithFallback(type);
        var effectiveOptions = new SandboxOptions {
            Type = provider.SandboxType,
            SandboxRoot = options.SandboxRoot,
            RestrictNetwork = options.RestrictNetwork,
            RestrictFileSystem = options.RestrictFileSystem,
            AllowedPaths = options.AllowedPaths,
            MemoryLimitMb = options.MemoryLimitMb,
            CpuLimitPercent = options.CpuLimitPercent,
            TimeLimitSeconds = options.TimeLimitSeconds,
            DockerImage = options.DockerImage,
            EnvironmentOverrides = options.EnvironmentOverrides
        };
        var info = await provider.CreateSandboxAsync(effectiveOptions, ct).ConfigureAwait(false);
        SetSandboxToProvider(info.SandboxId, provider.Provider);
        return info;
    }

    /// <inheritdoc/>
    public async Task DestroySandboxAsync(SandboxId sandboxId, CancellationToken ct = default) {
        if (ResolveProviderBySandboxId(sandboxId) is { } provider) {
            await provider.DestroySandboxAsync(sandboxId, ct).ConfigureAwait(false);
            TryRemoveSandboxToProvider(sandboxId);
            return;
        }

        _logger?.LogWarning("[SandboxManager] 沙箱 '{Id}' 不存在于任何 Provider 中", sandboxId);
    }

    /// <inheritdoc/>
    public SandboxInfo? GetSandboxInfo(SandboxId sandboxId) {
        var provider = ResolveProviderBySandboxId(sandboxId);
        return provider?.GetSandboxInfo(sandboxId);
    }

    /// <inheritdoc/>
    public string ResolvePath(string path, SandboxId sandboxId) {
        if (ResolveProviderBySandboxId(sandboxId) is { } provider) {
            return provider.ResolvePath(path, sandboxId);
        }

        _logger?.LogWarning("[SandboxManager] 沙箱 '{Id}' 不存在，返回原路径", sandboxId);
        return Path.GetFullPath(path);
    }

    /// <summary>
    /// O(1)查找sandboxId对应的provider — 先查冗余索引,miss时fallback线性遍历并补建索引。
    /// 返回借用句柄(SandboxProviderRef),调用方仅借用不释放,消除 JCC9305 误报。
    /// </summary>
    private SandboxProviderRef? ResolveProviderBySandboxId(SandboxId sandboxId) {
        if (_sandboxToProvider.TryGetValue(sandboxId, out var provider)) {
            return new SandboxProviderRef(provider);
        }

        foreach (var p in _providers.Values) {
            if (p.GetSandboxInfo(sandboxId) is not null) {
                SetSandboxToProvider(sandboxId, p);
                return new SandboxProviderRef(p);
            }
        }

        return null;
    }
    private (SandboxProviderRef Provider, bool FallbackUsed) ResolveProviderWithFallback(SandboxType type) {
        var resolved = SandboxProviderFallback.Resolve(_providers, type, _fallbackOrder, _logger, "SandboxManager");
        return (new SandboxProviderRef(resolved.Provider), resolved.FallbackUsed);
    }


    /// <inheritdoc/>
    public async Task<AbstractionsSandboxExecutionResult> ContinueExecutionAsync(ExecutionId executionId, string action, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(executionId);
        ArgumentException.ThrowIfNullOrEmpty(action);

        if (!_activeExecutions.TryGetValue(executionId, out var execution)) {
            return new AbstractionsSandboxExecutionResult {
                State = SandboxExecutionState.Failed,
                ExecutionId = executionId,
                Elapsed = TimeSpan.Zero,
                ErrorMessage = $"执行 ID '{executionId}' 不存在或已完成（可能已自然结束、已被终止，或超时后无人决策被自动终止）"
            };
        }

        execution.MarkDecision();

        if (action.Equals("stop", StringComparison.OrdinalIgnoreCase)) {
            return StopActiveExecution(executionId, execution);
        }

        if (action.Equals("wait", StringComparison.OrdinalIgnoreCase)) {
            var waitResult = await WaitActiveExecutionAsync(executionId, execution, ct).ConfigureAwait(false);
            if (waitResult.State == SandboxExecutionState.TimedOut) {
                ArmAutoStop(executionId);
            }
            return waitResult;
        }

        return new AbstractionsSandboxExecutionResult {
            State = SandboxExecutionState.Failed,
            ExecutionId = executionId,
            Elapsed = TimeSpan.Zero,
            ErrorMessage = $"未知操作: '{action}'。可用操作: wait (继续等待), stop (强行停止)"
        };
    }

    private AbstractionsSandboxExecutionResult StopActiveExecution(ExecutionId executionId, SandboxActiveExecution execution) {
        _logger?.LogInformation("[SandboxManager] LLM 决定强行停止执行 - ExecutionId: {Id}", executionId);
        ForceStopExecution(executionId);

        return new AbstractionsSandboxExecutionResult {
            State = SandboxExecutionState.ForceStopped,
            ExecutionId = executionId,
            Stdout = execution.StdoutBuilder.ToString(),
            Stderr = execution.StderrBuilder.ToString(),
            Elapsed = execution.Stopwatch.Elapsed,
            ConfiguredTimeout = execution.ConfiguredTimeout,
            ErrorMessage = "LLM 决定强行停止执行"
        };
    }

    private async Task<AbstractionsSandboxExecutionResult> WaitActiveExecutionAsync(
        ExecutionId executionId,
        SandboxActiveExecution execution,
        CancellationToken ct) {
        _logger?.LogInformation("[SandboxManager] LLM 决定继续等待 - ExecutionId: {Id}", executionId);

        var additionalTimeout = execution.ConfiguredTimeout;
        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        waitCts.CancelAfter(additionalTimeout);

        try {
            await Task.Run(() => execution.Process.WaitForExit(), waitCts.Token).ConfigureAwait(false);

            execution.Stopwatch.Stop();
            TryRemoveExecution(executionId);

            return new AbstractionsSandboxExecutionResult {
                State = execution.Process.HasExited && execution.Process.ExitCode == 0
                    ? SandboxExecutionState.Completed
                    : SandboxExecutionState.Failed,
                ExecutionId = executionId,
                Stdout = execution.StdoutBuilder.ToString(),
                Stderr = execution.StderrBuilder.ToString(),
                ExitCode = execution.Process.HasExited ? execution.Process.ExitCode : null,
                Elapsed = execution.Stopwatch.Elapsed,
                ConfiguredTimeout = execution.ConfiguredTimeout
            };
        } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
            _logger?.LogWarning("[SandboxManager] 继续等待再次超时 - ExecutionId: {Id}", executionId);

            return new AbstractionsSandboxExecutionResult {
                State = SandboxExecutionState.TimedOut,
                ExecutionId = executionId,
                Stdout = execution.StdoutBuilder.ToString(),
                Stderr = execution.StderrBuilder.ToString(),
                Elapsed = execution.Stopwatch.Elapsed,
                ConfiguredTimeout = execution.ConfiguredTimeout
            };
        }
    }

    /// <summary>
    /// 超时兜底 — 发出 TimedOut 后起算宽限期，到期仍无人决策（wait/stop）则强停在跑执行（TASK366）。
    /// 每次超时（首次 + 每次 wait 再超时）重新起算；等待期间 AI 一旦决策，旧定时器按决策代次自然作废。
    /// </summary>
    private void ArmAutoStop(ExecutionId executionId) {
        if (!JccFeatureFlags.SandboxTimeoutGuardEnabled || !JccFeatureFlags.SandboxTimeoutAutoStopEnabled) {
            return;
        }
        if (!_activeExecutions.TryGetValue(executionId, out var execution)) {
            return;
        }

        var generation = execution.DecisionGeneration;
        var grace = ResolveAutoStopGrace();
        _ = FireAndForgetTask<Unit>.Run(async ct => {
            await Task.Delay(grace, ct).ConfigureAwait(false);
            if (!_activeExecutions.TryGetValue(executionId, out var current)
                || current.DecisionGeneration != generation) {
                return;
            }

            _logger?.LogWarning("[SandboxManager] 超时后 {Grace}ms 内无人决策，自动终止执行 - ExecutionId: {Id}", grace.TotalMilliseconds, executionId);
            Diag.WriteLine($"[SANDBOX-AUTOSTOP] executionId={executionId} graceMs={grace.TotalMilliseconds:0}");
            ForceStopExecution(executionId);
        }, "sandbox-timeout-autostop", ex => _logger?.LogWarning(ex, "[SandboxManager] 超时自动终止任务异常"));
    }

    private void ForceStopExecution(ExecutionId executionId) {
        if (!TryRemoveExecution(executionId, out var execution)) {
            return;
        }

        try {
            if (!execution.Process.HasExited) {
                execution.Process.Kill(entireProcessTree: true);
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[SandboxManager] 强行停止进程失败 - ExecutionId: {Id}", executionId);
        }

        execution.Stopwatch.Stop();
    }

    private void SetExecution(ExecutionId executionId, SandboxActiveExecution execution) {
        var current = _activeExecutions;
        while (true) {
            var updated = current.SetItem(executionId, execution);
            if (Interlocked.CompareExchange(ref _activeExecutions, updated, current) == current) return;
            current = _activeExecutions;
        }
    }

    private void TryRemoveExecution(ExecutionId executionId) {
        var current = _activeExecutions;
        while (current.ContainsKey(executionId)) {
            var updated = current.Remove(executionId);
            if (Interlocked.CompareExchange(ref _activeExecutions, updated, current) == current) return;
            current = _activeExecutions;
        }
    }

    private bool TryRemoveExecution(ExecutionId executionId, [NotNullWhen(true)] out SandboxActiveExecution? execution) {
        execution = null;
        var current = _activeExecutions;
        while (current.ContainsKey(executionId)) {
            execution = current[executionId];
            var updated = current.Remove(executionId);
            if (Interlocked.CompareExchange(ref _activeExecutions, updated, current) == current) return true;
            current = _activeExecutions;
        }
        return false;
    }

    private void SetSandboxToProvider(SandboxId sandboxId, ISandboxProvider provider) {
        var current = _sandboxToProvider;
        while (true) {
            var updated = current.SetItem(sandboxId, provider);
            if (Interlocked.CompareExchange(ref _sandboxToProvider, updated, current) == current) return;
            current = _sandboxToProvider;
        }
    }

    private void TryRemoveSandboxToProvider(SandboxId sandboxId) {
        var current = _sandboxToProvider;
        while (current.ContainsKey(sandboxId)) {
            var updated = current.Remove(sandboxId);
            if (Interlocked.CompareExchange(ref _sandboxToProvider, updated, current) == current) return;
            current = _sandboxToProvider;
        }
    }

    /// <summary>异步释放资源 — 异步释放生命周期 Actor 并完成基类异步释放。</summary>
    public override async ValueTask DisposeAsync() {
        await _lifecycleActor.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }
}

internal sealed class SandboxActiveExecution {
    /// <summary>获取执行标识。</summary>
    public required ExecutionId ExecutionId { get; init; }
    /// <summary>获取进程。</summary>
    public required Process Process { get; init; }
    /// <summary>获取标准输出构建器。</summary>
    public required StringBuilder StdoutBuilder { get; init; }
    /// <summary>获取标准错误构建器。</summary>
    public required StringBuilder StderrBuilder { get; init; }
    /// <summary>获取计时器。</summary>
    public required Stopwatch Stopwatch { get; init; }
    /// <summary>获取配置超时时间。</summary>
    public required TimeSpan ConfiguredTimeout { get; init; }
    /// <summary>获取原始命令。</summary>
    public required string OriginalCommand { get; init; }

    private int _decisionGeneration;

    /// <summary>记录一次 AI 决策（wait/stop）— 令已排队的超时兜底定时器失效。</summary>
    public void MarkDecision() => Interlocked.Increment(ref _decisionGeneration);

    /// <summary>读取当前决策代次（0 = 超时后尚未有 AI 决策）。</summary>
    public int DecisionGeneration => Volatile.Read(ref _decisionGeneration);
}