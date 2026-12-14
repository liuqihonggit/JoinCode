namespace Core.DependencyInjection;

/// <summary>
/// 后台事件唤醒器实现 — 按会话投递，会话空闲则开一轮（ADR 0171）
/// <para>
/// 只做"空闲时开轮"：轮次在跑时直接返回 <see cref="JoinCode.Abstractions.Interfaces.WakeOutcome.RunningNoop"/>，
/// 不重复投递（轮内注入与步首排空已有各自通道）。同类事件按 (会话,类别) 做 500ms 冷却，
/// 防止工具反复告警或成批完成事件把宿主拉爆。
/// </para>
/// </summary>
public sealed class AgentWaker : JoinCode.Abstractions.Interfaces.IAgentWaker, JoinCode.Abstractions.Interfaces.IAgentWakeTargetRegistry {
    /// <summary>同类事件冷却窗口（毫秒）— 一次投递窗口内的重复事件直接丢弃</summary>
    private static readonly int WakeCooldownMs = FeatureFlagCatalog.GetInt("AgentWaker.WakeCooldownMs"); // yaml默认 500

    private readonly ConcurrentDictionary<string, JoinCode.Abstractions.Interfaces.IAgentWakeTarget> _targets = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _lastWakeTicks = new(StringComparer.Ordinal);
    private readonly ILogger<AgentWaker>? _logger;

    private long _startedTurn;
    private long _runningNoop;
    private long _throttled;
    private long _noTarget;
    private long _rejected;

    /// <summary>构造函数 — 注入可选日志记录器</summary>
    /// <param name="logger">日志记录器</param>
    public AgentWaker(ILogger<AgentWaker>? logger = null) {
        _logger = logger;
    }

    /// <inheritdoc />
    public void Register(string sessionId, JoinCode.Abstractions.Interfaces.IAgentWakeTarget target) {
        if (string.IsNullOrWhiteSpace(sessionId) || target is null)
            return;
        _targets[sessionId] = target;
        _logger?.LogInformation("[AgentWaker] 注册唤醒目标 session={Session} target={Target}", sessionId, target.GetType().Name);
    }

    /// <inheritdoc />
    public void Unregister(string sessionId) {
        if (_targets.TryRemove(sessionId, out _))
            _logger?.LogInformation("[AgentWaker] 注销唤醒目标 session={Session}", sessionId);
    }

    /// <inheritdoc />
    public bool HasTarget(string sessionId) => !string.IsNullOrWhiteSpace(sessionId) && _targets.ContainsKey(sessionId);

    /// <inheritdoc />
    public Task<JoinCode.Abstractions.Interfaces.WakeOutcome> WakeAsync(
        string sessionId,
        JoinCode.Abstractions.Interfaces.WakeReason reason,
        string text,
        CancellationToken ct = default) {
        if (ct.IsCancellationRequested || string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(text)) {
            Interlocked.Increment(ref _rejected);
            return Task.FromResult(JoinCode.Abstractions.Interfaces.WakeOutcome.Rejected);
        }

        if (!TryAcquireCooldown(sessionId, reason)) {
            Interlocked.Increment(ref _throttled);
            return Task.FromResult(JoinCode.Abstractions.Interfaces.WakeOutcome.Throttled);
        }

        if (!_targets.TryGetValue(sessionId, out var target)) {
            Interlocked.Increment(ref _noTarget);
            _logger?.LogDebug("[AgentWaker] 会话无唤醒目标，事件只留在队列 session={Session} reason={Reason}", sessionId, reason);
            return Task.FromResult(JoinCode.Abstractions.Interfaces.WakeOutcome.NoTarget);
        }

        try {
            if (target.IsTurnRunning(sessionId)) {
                Interlocked.Increment(ref _runningNoop);
                _logger?.LogDebug("[AgentWaker] 会话有在途轮次，交由轮内注入/步首排空 session={Session} reason={Reason}", sessionId, reason);
                return Task.FromResult(JoinCode.Abstractions.Interfaces.WakeOutcome.RunningNoop);
            }

            if (target.TryStartTurn(sessionId, text)) {
                Interlocked.Increment(ref _startedTurn);
                _logger?.LogInformation("[AgentWaker] 空闲会话已开出 wakeup turn session={Session} reason={Reason} 长度={Len}",
                    sessionId, reason, text.Length);
                return Task.FromResult(JoinCode.Abstractions.Interfaces.WakeOutcome.StartedTurn);
            }

            Interlocked.Increment(ref _rejected);
            _logger?.LogWarning("[AgentWaker] 宿主拒绝开轮 session={Session} reason={Reason}", sessionId, reason);
            return Task.FromResult(JoinCode.Abstractions.Interfaces.WakeOutcome.Rejected);
        } catch (Exception ex) {
            Interlocked.Increment(ref _rejected);
            _logger?.LogWarning(ex, "[AgentWaker] 唤醒目标抛出 session={Session} reason={Reason}", sessionId, reason);
            return Task.FromResult(JoinCode.Abstractions.Interfaces.WakeOutcome.Rejected);
        }
    }

    /// <inheritdoc />
    public JoinCode.Abstractions.Interfaces.AgentWakeStats GetStats() => new(
        Interlocked.Read(ref _startedTurn),
        Interlocked.Read(ref _runningNoop),
        Interlocked.Read(ref _throttled),
        Interlocked.Read(ref _noTarget),
        Interlocked.Read(ref _rejected));

    /// <summary>冷却判定 — 同一 (会话, 类别) 在窗口内只放行一次</summary>
    private bool TryAcquireCooldown(string sessionId, JoinCode.Abstractions.Interfaces.WakeReason reason) {
        var key = $"{sessionId}|{reason}";
        var now = Environment.TickCount64;
        if (_lastWakeTicks.TryGetValue(key, out var last) && now - last < WakeCooldownMs)
            return false;
        _lastWakeTicks[key] = now;
        return true;
    }
}
