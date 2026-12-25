namespace Core.Agents.Coordinator;

/// <summary>
/// 蜂群生命周期状态机 — 将 <see cref="SwarmLifecycleState"/> 的合法迁移集中为显式迁移表，
/// 由 <see cref="StateMachine{TState}"/> 校验；登记于 <c>resources/jcca/state_machines.yaml</c>。
/// </summary>
public sealed class SwarmStateMachine {
    private static readonly FrozenDictionary<SwarmLifecycleState, FrozenSet<SwarmLifecycleState>> Transitions =
        new Dictionary<SwarmLifecycleState, FrozenSet<SwarmLifecycleState>> {
            [SwarmLifecycleState.Queued] = new[] { SwarmLifecycleState.Running, SwarmLifecycleState.Deleting }.ToFrozenSet(),
            [SwarmLifecycleState.Running] = new[] { SwarmLifecycleState.Completed, SwarmLifecycleState.Unmet, SwarmLifecycleState.Deleting }.ToFrozenSet(),
            [SwarmLifecycleState.Completed] = new[] { SwarmLifecycleState.Running, SwarmLifecycleState.Deleting }.ToFrozenSet(),
            [SwarmLifecycleState.Unmet] = new[] { SwarmLifecycleState.Running, SwarmLifecycleState.Deleting }.ToFrozenSet(),
            [SwarmLifecycleState.Deleting] = new[] { SwarmLifecycleState.Deleted }.ToFrozenSet(),
            [SwarmLifecycleState.Deleted] = Array.Empty<SwarmLifecycleState>().ToFrozenSet()
        }.ToFrozenDictionary();

    private readonly StateMachine<SwarmLifecycleState> _machine;

    /// <summary>以指定初始状态构造蜂群状态机。</summary>
    /// <param name="initialState">初始生命周期状态。</param>
    /// <param name="clock">可选时钟服务。</param>
    public SwarmStateMachine(SwarmLifecycleState initialState, IClockService? clock = null) {
        _machine = new StateMachine<SwarmLifecycleState>(Transitions, initialState, clock);
    }

    /// <summary>获取当前状态。</summary>
    public SwarmLifecycleState CurrentState => _machine.CurrentState;

    /// <summary>转移到目标状态；非法迁移抛出异常。</summary>
    /// <param name="target">目标状态。</param>
    public void TransitionTo(SwarmLifecycleState target) => _machine.TransitionTo(target);
}