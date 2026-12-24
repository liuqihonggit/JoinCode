namespace Core.Agents.Coordinator.Liveness;

/// <summary>子代理恢复状态机 — 每个 Agent 独立迁移，CAS 保证并发下只有一个事件生效。</summary>
internal enum SubAgentStallDefensePhase {
    /// <summary>空闲，等待卡死事件。</summary>
    Idle,
    /// <summary>正在执行 L3 激活。</summary>
    Activating,
    /// <summary>激活成功，等待恢复或超时。</summary>
    AwaitingRecovery,
    /// <summary>正在执行 L4 压缩。</summary>
    Compacting,
}

/// <summary>子代理恢复事件。</summary>
internal enum SubAgentStallDefenseEvent {
    /// <summary>检测到单点卡死。</summary>
    Stalled,
    /// <summary>激活成功。</summary>
    ActivationSucceeded,
    /// <summary>激活失败。</summary>
    ActivationFailed,
    /// <summary>观察到恢复。</summary>
    RecoveryObserved,
    /// <summary>恢复等待超时。</summary>
    RecoveryTimeout,
    /// <summary>检测到链路卡死。</summary>
    ChainStalled,
    /// <summary>压缩完成。</summary>
    CompactionCompleted,
    /// <summary>异常或取消导致的中止，回到空闲。</summary>
    Aborted,
}

/// <summary>
/// 子代理恢复状态机注册表 — 冻结迁移表 + 不可变快照 CAS。
/// 仅持有进行中的 Agent；回到 <see cref="SubAgentStallDefensePhase.Idle"/> 即移除记录。
/// </summary>
internal sealed class SubAgentRecoveryStateMachine {
    private readonly record struct Key(SubAgentStallDefensePhase From, SubAgentStallDefenseEvent Event);

    private static readonly FrozenDictionary<Key, SubAgentStallDefensePhase> Transitions =
        new Dictionary<Key, SubAgentStallDefensePhase> {
            [new(SubAgentStallDefensePhase.Idle, SubAgentStallDefenseEvent.Stalled)] = SubAgentStallDefensePhase.Activating,
            [new(SubAgentStallDefensePhase.Activating, SubAgentStallDefenseEvent.ActivationSucceeded)] = SubAgentStallDefensePhase.AwaitingRecovery,
            [new(SubAgentStallDefensePhase.Activating, SubAgentStallDefenseEvent.ActivationFailed)] = SubAgentStallDefensePhase.Compacting,
            [new(SubAgentStallDefensePhase.Activating, SubAgentStallDefenseEvent.RecoveryObserved)] = SubAgentStallDefensePhase.Idle,
            [new(SubAgentStallDefensePhase.Activating, SubAgentStallDefenseEvent.Aborted)] = SubAgentStallDefensePhase.Idle,
            [new(SubAgentStallDefensePhase.AwaitingRecovery, SubAgentStallDefenseEvent.RecoveryObserved)] = SubAgentStallDefensePhase.Idle,
            [new(SubAgentStallDefensePhase.AwaitingRecovery, SubAgentStallDefenseEvent.RecoveryTimeout)] = SubAgentStallDefensePhase.Compacting,
            [new(SubAgentStallDefensePhase.AwaitingRecovery, SubAgentStallDefenseEvent.Aborted)] = SubAgentStallDefensePhase.Idle,
            [new(SubAgentStallDefensePhase.Idle, SubAgentStallDefenseEvent.ChainStalled)] = SubAgentStallDefensePhase.Compacting,
            [new(SubAgentStallDefensePhase.Activating, SubAgentStallDefenseEvent.ChainStalled)] = SubAgentStallDefensePhase.Compacting,
            [new(SubAgentStallDefensePhase.AwaitingRecovery, SubAgentStallDefenseEvent.ChainStalled)] = SubAgentStallDefensePhase.Compacting,
            [new(SubAgentStallDefensePhase.Compacting, SubAgentStallDefenseEvent.CompactionCompleted)] = SubAgentStallDefensePhase.Idle,
            [new(SubAgentStallDefensePhase.Compacting, SubAgentStallDefenseEvent.Aborted)] = SubAgentStallDefensePhase.Idle,
        }.ToFrozenDictionary();

    private volatile ImmutableHamT<AgentId, SubAgentStallDefensePhase> _phases =
        ImmutableHamT<AgentId, SubAgentStallDefensePhase>.Empty;

    /// <summary>当前跟踪的进行中 Agent 数量。</summary>
    internal int Count => _phases.Count;

    /// <summary>查询指定 Agent 的当前状态；未记录视为 <see cref="SubAgentStallDefensePhase.Idle"/>。</summary>
    internal SubAgentStallDefensePhase GetPhase(AgentId agentId) =>
        _phases.TryGetValue(agentId, out var phase) ? phase : SubAgentStallDefensePhase.Idle;

    /// <summary>尝试对指定 Agent 应用事件；迁移不合法或并发竞争失败返回 false。</summary>
    internal bool TryTransit(AgentId agentId, SubAgentStallDefenseEvent evt, out SubAgentStallDefensePhase previous, out SubAgentStallDefensePhase next) {
        if (agentId.IsEmpty) throw new ArgumentException("Value cannot be null or empty.", nameof(agentId));
        while (true) {
            var current = _phases;
            previous = current.TryGetValue(agentId, out var phase) ? phase : SubAgentStallDefensePhase.Idle;
            if (!Transitions.TryGetValue(new Key(previous, evt), out next)) {
                return false;
            }

            var updated = next == SubAgentStallDefensePhase.Idle
                ? current.Remove(agentId)
                : current.SetItem(agentId, next);
            if (Interlocked.CompareExchange(ref _phases, updated, current) == current) {
                return true;
            }
        }
    }

    /// <summary>清空全部状态（仅释放路径使用）。</summary>
    internal void Clear() {
        while (true) {
            var current = _phases;
            if (Interlocked.CompareExchange(ref _phases, ImmutableHamT<AgentId, SubAgentStallDefensePhase>.Empty, current) == current) {
                return;
            }
        }
    }
}