namespace Core.Context.Compact;

/// <summary>
/// MapReduce 上下文折叠状态（DSG084 §4.3）— 按一次压缩事件实例化。
/// </summary>
public enum ContextMapFoldState {
    /// <summary>起始：尚未决定路径。</summary>
    Idle,
    /// <summary>终点：影子模式已写索引与台账，不切窗口（继续 Legacy 压缩）。</summary>
    ShadowRecorded,
    /// <summary>已构造替换历史并切换窗口。</summary>
    Switched,
    /// <summary>终点：回退 Legacy 压缩完成。</summary>
    LegacyCompacted,
    /// <summary>终点：新窗口继续且 map 指针/检索可用。</summary>
    ActiveWithMap,
    /// <summary>终点：新窗口继续且无指针/检索（消融臂）。</summary>
    ActiveNoMap
}

/// <summary>
/// MapReduce 上下文折叠状态机 — 显式迁移表（ADR 0040 / DSG084 §4.3）。
/// </summary>
public sealed class ContextMapFoldStateMachine {
    private static readonly FrozenDictionary<ContextMapFoldState, FrozenSet<ContextMapFoldState>> Transitions = CreateTransitions();
    private static readonly FrozenSet<ContextMapFoldState> TerminalStates = new HashSet<ContextMapFoldState> {
        ContextMapFoldState.ShadowRecorded,
        ContextMapFoldState.LegacyCompacted,
        ContextMapFoldState.ActiveWithMap,
        ContextMapFoldState.ActiveNoMap,
    }.ToFrozenSet();

    private readonly StateMachine<ContextMapFoldState> _machine;

    /// <summary>构造一次压缩事件的状态机实例（初始状态 <see cref="ContextMapFoldState.Idle"/>）。</summary>
    public ContextMapFoldStateMachine() {
        _machine = new StateMachine<ContextMapFoldState>(Transitions, ContextMapFoldState.Idle, TerminalStates);
    }

    /// <summary>当前状态。</summary>
    public ContextMapFoldState CurrentState => _machine.CurrentState;

    /// <summary>是否已到终点状态。</summary>
    public bool IsTerminal => _machine.IsTerminalState();

    /// <summary>按迁移表尝试迁移到目标状态；非法迁移返回 false 并保持原状态。</summary>
    /// <param name="target">目标状态。</param>
    /// <returns>迁移成功返回 true。</returns>
    public bool TryTransitionTo(ContextMapFoldState target) => _machine.TryTransitionTo(target);

    private static FrozenDictionary<ContextMapFoldState, FrozenSet<ContextMapFoldState>> CreateTransitions() =>
        new Dictionary<ContextMapFoldState, FrozenSet<ContextMapFoldState>> {
            [ContextMapFoldState.Idle] = new HashSet<ContextMapFoldState> {
                ContextMapFoldState.ShadowRecorded,
                ContextMapFoldState.Switched,
                ContextMapFoldState.LegacyCompacted,
            }.ToFrozenSet(),
            [ContextMapFoldState.Switched] = new HashSet<ContextMapFoldState> {
                ContextMapFoldState.ActiveWithMap,
                ContextMapFoldState.ActiveNoMap,
            }.ToFrozenSet(),
            [ContextMapFoldState.ShadowRecorded] = new HashSet<ContextMapFoldState>().ToFrozenSet(),
            [ContextMapFoldState.LegacyCompacted] = new HashSet<ContextMapFoldState>().ToFrozenSet(),
            [ContextMapFoldState.ActiveWithMap] = new HashSet<ContextMapFoldState>().ToFrozenSet(),
            [ContextMapFoldState.ActiveNoMap] = new HashSet<ContextMapFoldState>().ToFrozenSet(),
        }.ToFrozenDictionary();
}
