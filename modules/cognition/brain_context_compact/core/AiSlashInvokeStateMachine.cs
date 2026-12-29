namespace Core.Context.Compact;

/// <summary>
/// AI 主动斜杠命令状态（DSG084 §4.3）— 按一次模型调用实例化。
/// </summary>
public enum AiSlashInvokeState {
    /// <summary>起始：等待判定。</summary>
    Idle,
    /// <summary>已入队，等待回合结束执行。</summary>
    Queued,
    /// <summary>回合末正在执行。</summary>
    Executing,
    /// <summary>终点：影子模式已记录意图，不执行。</summary>
    ShadowRecorded,
    /// <summary>终点：命令执行成功。</summary>
    Completed,
    /// <summary>终点：命令执行失败/超时，历史未动。</summary>
    FallbackLegacy,
    /// <summary>终点：拒绝（开关关闭/白名单外/参数非法）。</summary>
    Rejected
}

/// <summary>
/// AI 主动斜杠命令状态机 — 显式迁移表（ADR 0040 / DSG084 §4.3）。
/// </summary>
public sealed class AiSlashInvokeStateMachine {
    private static readonly FrozenDictionary<AiSlashInvokeState, FrozenSet<AiSlashInvokeState>> Transitions = CreateTransitions();
    private static readonly FrozenSet<AiSlashInvokeState> TerminalStates = new HashSet<AiSlashInvokeState> {
        AiSlashInvokeState.ShadowRecorded,
        AiSlashInvokeState.Completed,
        AiSlashInvokeState.FallbackLegacy,
        AiSlashInvokeState.Rejected,
    }.ToFrozenSet();

    private readonly StateMachine<AiSlashInvokeState> _machine;

    /// <summary>构造一次调用请求的状态机实例（初始状态 <see cref="AiSlashInvokeState.Idle"/>）。</summary>
    public AiSlashInvokeStateMachine() {
        _machine = new StateMachine<AiSlashInvokeState>(Transitions, AiSlashInvokeState.Idle, TerminalStates);
    }

    /// <summary>当前状态。</summary>
    public AiSlashInvokeState CurrentState => _machine.CurrentState;

    /// <summary>是否已到终点状态。</summary>
    public bool IsTerminal => _machine.IsTerminalState();

    /// <summary>按迁移表尝试迁移到目标状态；非法迁移返回 false 并保持原状态。</summary>
    /// <param name="target">目标状态。</param>
    /// <returns>迁移成功返回 true。</returns>
    public bool TryTransitionTo(AiSlashInvokeState target) => _machine.TryTransitionTo(target);

    private static FrozenDictionary<AiSlashInvokeState, FrozenSet<AiSlashInvokeState>> CreateTransitions() =>
        new Dictionary<AiSlashInvokeState, FrozenSet<AiSlashInvokeState>> {
            [AiSlashInvokeState.Idle] = new HashSet<AiSlashInvokeState> {
                AiSlashInvokeState.Queued,
                AiSlashInvokeState.Executing,
                AiSlashInvokeState.ShadowRecorded,
                AiSlashInvokeState.Rejected,
            }.ToFrozenSet(),
            [AiSlashInvokeState.Queued] = new HashSet<AiSlashInvokeState> {
                AiSlashInvokeState.Executing,
                AiSlashInvokeState.Rejected,
            }.ToFrozenSet(),
            [AiSlashInvokeState.Executing] = new HashSet<AiSlashInvokeState> {
                AiSlashInvokeState.Completed,
                AiSlashInvokeState.FallbackLegacy,
            }.ToFrozenSet(),
            [AiSlashInvokeState.ShadowRecorded] = new HashSet<AiSlashInvokeState>().ToFrozenSet(),
            [AiSlashInvokeState.Completed] = new HashSet<AiSlashInvokeState>().ToFrozenSet(),
            [AiSlashInvokeState.FallbackLegacy] = new HashSet<AiSlashInvokeState>().ToFrozenSet(),
            [AiSlashInvokeState.Rejected] = new HashSet<AiSlashInvokeState>().ToFrozenSet(),
        }.ToFrozenDictionary();
}
