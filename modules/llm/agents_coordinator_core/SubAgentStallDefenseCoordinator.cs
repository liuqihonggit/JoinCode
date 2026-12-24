namespace Core.Agents.Coordinator.Liveness;

/// <summary>
/// 子代理卡死防护协调器 — 纵深防御集成层（ADR 0106）
/// <para>
/// 组装 L2 检测 + L3 干预 + L4 恢复，提供统一启动/停止接口：
/// 1. 启动 SubAgentLivenessScanner 后台扫描
/// 2. 订阅 AgentStalled 事件 → SubAgentActivator 激活 → 等待恢复 → 仍卡死则 ProgressiveCompactor 压缩
/// 3. 订阅 ChainStalled 事件 → ProgressiveCompactor 压缩链上所有节点
/// </para>
/// </summary>
public sealed partial class SubAgentStallDefenseCoordinator : IAsyncDisposable {
    private readonly SubAgentLivenessScanner _scanner;
    private readonly SubAgentActivator _activator;
    private readonly ProgressiveCompactor _compactor;
    private readonly SubAgentLivenessOptions _options;
    private readonly IToolLifecycleKiller? _toolLifecycleKiller;
    private readonly ILogger? _logger;
    private readonly Func<DateTimeOffset> _clock;
    private readonly FireAndForgetTracker _fft = new();
    private readonly SubAgentRecoveryStateMachine _states = new();
    private IDisposable? _agentStalledSubscription;
    private IDisposable? _chainStalledSubscription;
    private bool _disposed;

    /// <summary>
    /// 构造子代理卡死防护协调器
    /// </summary>
    /// <param name="scanner">后台扫描器（L2 检测）</param>
    /// <param name="activator">激活动作（L3 干预）</param>
    /// <param name="compactor">渐进式压缩（L4 恢复）</param>
    /// <param name="options">卡死检测配置</param>
    /// <param name="toolLifecycleKiller">工具生命周期杀手（ADR 0152，子代理放弃时杀死其 bash 子进程，可选）</param>
    /// <param name="logger">日志记录器（可选）</param>
    /// <param name="clock">时钟函数（可选，测试注入）</param>
    public SubAgentStallDefenseCoordinator(
        SubAgentLivenessScanner scanner,
        SubAgentActivator activator,
        ProgressiveCompactor compactor,
        SubAgentLivenessOptions options,
        IToolLifecycleKiller? toolLifecycleKiller = null,
        ILogger? logger = null,
        Func<DateTimeOffset>? clock = null) {
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _activator = activator ?? throw new ArgumentNullException(nameof(activator));
        _compactor = compactor ?? throw new ArgumentNullException(nameof(compactor));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _toolLifecycleKiller = toolLifecycleKiller;
        _logger = logger;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// 启动卡死防护 — 订阅事件 + 启动扫描器
    /// </summary>
    public void Start() {
        _agentStalledSubscription = _scanner.SubscribeAgentStalled(OnAgentStalled);
        _chainStalledSubscription = _scanner.SubscribeChainStalled(OnChainStalled);
        _scanner.Start();
        _logger?.LogInformation("[SubAgentStallDefense] 纵深防御体系已启动");
    }

    /// <summary>
    /// 标记子代理已恢复 — 干预后调用
    /// </summary>
    public void MarkRecovered(AgentId agentId) {
        _scanner.MarkRecovered(agentId);
        if (TryTransition(agentId, SubAgentStallDefenseEvent.RecoveryObserved, out var previous, out _)) {
            _logger?.LogInformation("[SubAgentStallDefense] Agent {AgentId} 已恢复：{From} → Idle，清除激活记录", agentId, previous);
        } else {
            _logger?.LogDebug("[SubAgentStallDefense] Agent {AgentId} 无进行中恢复状态，已同步扫描器恢复", agentId);
        }
    }

    private bool TryTransition(
        AgentId agentId,
        SubAgentStallDefenseEvent evt,
        out SubAgentStallDefensePhase previous,
        out SubAgentStallDefensePhase next) {
        if (_states.TryTransit(agentId, evt, out previous, out next)) {
            _logger?.LogDebug("[SubAgentStallDefense] FSM {AgentId}: {From} --{Event}--> {To} @ {Time}",
                agentId, previous, evt, next, _clock());
            return true;
        }
        _logger?.LogDebug("[SubAgentStallDefense] FSM {AgentId}: 拒绝非法/并发重复迁移 {Event}（当前 {Phase}）",
            agentId, evt, _states.GetPhase(agentId));
        return false;
    }

    /// <summary>
    /// 单点卡死事件处理 — 激活 → 等待恢复 → 仍卡死则压缩
    /// </summary>
    private void OnAgentStalled(object? sender, SubAgentStalledEventArgs e) {
        _logger?.LogDebug("[SubAgentStallDefense] 收到单点卡死事件: Agent {AgentId}，最后活动: {LastActivity}",
            e.AgentId, e.LastActivityAt);
        _fft.Register(async ct => await HandleAgentStalledAsync(e).ConfigureAwait(false), "agent-stalled");
    }

    /// <summary>
    /// 单点卡死处理逻辑
    /// </summary>
    private async Task HandleAgentStalledAsync(SubAgentStalledEventArgs e) {
        var agentId = e.AgentId;
        try {
            // 显式状态机：Idle --Stalled--> Activating；重复事件（Activating/AwaitingRecovery/Compacting）按表拒绝
            if (!TryTransition(agentId, SubAgentStallDefenseEvent.Stalled, out _, out _)) {
                _logger?.LogDebug("[SubAgentStallDefense] Agent {AgentId} 已有进行中恢复流程，跳过重复激活", agentId);
                return;
            }

            // L3 激活
            _logger?.LogInformation("[SubAgentStallDefense] Agent {AgentId} 触发 L3 激活", agentId);
            var activationResult = await _activator.ActivateAsync(agentId, _options.IdleThresholdSeconds).ConfigureAwait(false);

            if (!activationResult.Success) {
                _logger?.LogWarning("[SubAgentStallDefense] Agent {AgentId} 激活失败: {Reason}",
                    agentId, activationResult.Reason);
                // Activating --ActivationFailed--> Compacting：先杀死工具子进程（ADR 0152 防孤儿），再走 L4 压缩，完成后回 Idle
                if (TryTransition(agentId, SubAgentStallDefenseEvent.ActivationFailed, out _, out _)) {
                    await EscalateCompactionAsync(agentId, "激活失败").ConfigureAwait(false);
                }
                return;
            }

            // Activating --ActivationSucceeded--> AwaitingRecovery；若期间已恢复/链路压缩则拒绝，不重复排等待
            if (!TryTransition(agentId, SubAgentStallDefenseEvent.ActivationSucceeded, out _, out _)) {
                _logger?.LogDebug("[SubAgentStallDefense] Agent {AgentId} 激活返回时状态已变化，跳过等待恢复", agentId);
                return;
            }

            // 等待恢复（由 Scanner 在下次扫描时检测到活动后调用 MarkRecovered；或超时走 RecoveryTimeout）
            _fft.Register(async ct => await WaitForRecoveryAsync(agentId).ConfigureAwait(false), "wait-recovery");
        } catch (OperationCanceledException) {
            TryTransition(agentId, SubAgentStallDefenseEvent.Aborted, out _, out _);
        } catch (Exception ex) {
            TryTransition(agentId, SubAgentStallDefenseEvent.Aborted, out _, out _);
            _logger?.LogError(ex, "[SubAgentStallDefense] HandleAgentStalledAsync 异常: {AgentId}", agentId);
        }
    }

    /// <summary>
    /// 等待子代理恢复 — 超时后触发 L4 压缩
    /// </summary>
    private async Task WaitForRecoveryAsync(AgentId agentId) {
        try {
            await Task.Delay(TimeSpan.FromSeconds(_options.ActivationRecoverySeconds)).ConfigureAwait(false);

            // AwaitingRecovery --RecoveryTimeout--> Compacting；已恢复/状态被链路压缩接管时按表拒绝
            if (!TryTransition(agentId, SubAgentStallDefenseEvent.RecoveryTimeout, out _, out _)) {
                _logger?.LogDebug("[SubAgentStallDefense] Agent {AgentId} 已恢复或状态已变化，跳过 L4 压缩", agentId);
                return;
            }

            _logger?.LogWarning("[SubAgentStallDefense] Agent {AgentId} 激活后 {Seconds}s 仍未恢复，触发 L4 压缩",
                agentId, _options.ActivationRecoverySeconds);
            await EscalateCompactionAsync(agentId, "恢复超时").ConfigureAwait(false);
        } catch (OperationCanceledException) {
            TryTransition(agentId, SubAgentStallDefenseEvent.Aborted, out _, out _);
        } catch (Exception ex) {
            TryTransition(agentId, SubAgentStallDefenseEvent.Aborted, out _, out _);
            _logger?.LogError(ex, "[SubAgentStallDefense] WaitForRecoveryAsync 异常: {AgentId}", agentId);
        }
    }

    /// <summary>统一 L4 升级动作：杀子进程 + 渐进压缩 + CompactionCompleted/Aborted 收尾，保证状态不残留。</summary>
    private async Task EscalateCompactionAsync(AgentId agentId, string reason) {
        try {
            var killed = _toolLifecycleKiller?.KillByAgent(agentId) ?? 0;
            if (killed > 0) {
                _logger?.LogWarning("[SubAgentStallDefense] Agent {AgentId} {Reason}，杀死 {Count} 个工具子进程", agentId, reason, killed);
            }
            await _compactor.CompactProgressiveAsync(agentId).ConfigureAwait(false);
            TryTransition(agentId, SubAgentStallDefenseEvent.CompactionCompleted, out _, out _);
        } catch (OperationCanceledException) {
            TryTransition(agentId, SubAgentStallDefenseEvent.Aborted, out _, out _);
        } catch (Exception ex) {
            TryTransition(agentId, SubAgentStallDefenseEvent.Aborted, out _, out _);
            _logger?.LogError(ex, "[SubAgentStallDefense] EscalateCompactionAsync 异常: {AgentId}（{Reason}）", agentId, reason);
        }
    }

    /// <summary>
    /// 链路卡死事件处理 — 压缩链上所有 Confirmed 节点
    /// </summary>
    private void OnChainStalled(object? sender, ChainStallResult e) {
        _logger?.LogDebug("[SubAgentStallDefense] 收到链路卡死事件: {Chain}（{Confirmed}/{Total} 节点确认）",
            string.Join("→", e.Chain), e.ConfirmedNodes, e.TotalNodes);
        _fft.Register(async ct => await HandleChainStalledAsync(e).ConfigureAwait(false), "chain-stalled");
    }

    /// <summary>
    /// 链路卡死处理逻辑
    /// </summary>
    private async Task HandleChainStalledAsync(ChainStallResult e) {
        try {
            _logger?.LogWarning("[SubAgentStallDefense] 链路卡死: {Chain}，开始压缩所有节点",
                string.Join("→", e.Chain));

            // 从叶子到根依次杀死工具子进程（ADR 0152 防孤儿）+ 压缩；状态机避免与单点恢复重复压缩
            foreach (var chainId in e.Chain) {
                var agentId = AgentId.From(chainId);
                if (!TryTransition(agentId, SubAgentStallDefenseEvent.ChainStalled, out _, out _)) {
                    _logger?.LogDebug("[SubAgentStallDefense] 链路卡死：Agent {AgentId} 已在压缩中，跳过重复压缩", agentId);
                    continue;
                }
                await EscalateCompactionAsync(agentId, "链路卡死").ConfigureAwait(false);
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogError(ex, "[SubAgentStallDefense] HandleChainStalledAsync 异常");
        }
    }

    /// <summary>
    /// 释放协调器资源
    /// </summary>
    public async ValueTask DisposeAsync() {
        if (_disposed) return;
        _disposed = true;
        _logger?.LogInformation("[SubAgentStallDefense] 纵深防御体系停止，清理 {Count} 个进行中恢复状态", _states.Count);
        _agentStalledSubscription?.Dispose();
        _agentStalledSubscription = null;
        _chainStalledSubscription?.Dispose();
        _chainStalledSubscription = null;
        _states.Clear();
        await _fft.DisposeAsync(TimeSpan.Zero).ConfigureAwait(false);
        await _scanner.DisposeAsync().ConfigureAwait(false);
    }
}