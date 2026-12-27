namespace Core.Context.Compact;

/// <summary>
/// 上下文交接状态 — 一次压缩事件内的显式状态机状态（DSG082 §4）。
/// </summary>
public enum ContextHandoffState {
    /// <summary>起始：当前窗口沿用现有压缩链。</summary>
    Legacy,
    /// <summary>交接文档生成与校验中。</summary>
    HandoffWriting,
    /// <summary>交接文档通过校验，准备安装替换历史。</summary>
    WindowSwitched,
    /// <summary>终点：影子模式已记录交接文档，行为不变（继续 Legacy）。</summary>
    ShadowRecorded,
    /// <summary>终点：回退现有渐进式压缩完成。</summary>
    LegacyCompacted,
    /// <summary>终点：新窗口继续且档案可检索。</summary>
    ActiveWithArchive,
    /// <summary>终点：新窗口继续且档案检索关闭。</summary>
    ActiveNoArchive,
    /// <summary>终点：拒绝切窗，保留原历史。</summary>
    Rejected
}

/// <summary>
/// 上下文交接状态机 — 显式迁移表（ADR 0040 / DSG082 §4），按一次压缩事件实例化。
/// </summary>
public sealed class ContextHandoffStateMachine {
    private static readonly FrozenDictionary<ContextHandoffState, FrozenSet<ContextHandoffState>> Transitions = CreateTransitions();
    private static readonly FrozenSet<ContextHandoffState> TerminalStates = new HashSet<ContextHandoffState> {
        ContextHandoffState.ShadowRecorded,
        ContextHandoffState.LegacyCompacted,
        ContextHandoffState.ActiveWithArchive,
        ContextHandoffState.ActiveNoArchive,
        ContextHandoffState.Rejected,
    }.ToFrozenSet();

    private readonly StateMachine<ContextHandoffState> _machine;

    /// <summary>
    /// 构造一次压缩事件的状态机实例（初始状态 <see cref="ContextHandoffState.Legacy"/>）。
    /// </summary>
    public ContextHandoffStateMachine() {
        _machine = new StateMachine<ContextHandoffState>(Transitions, ContextHandoffState.Legacy, TerminalStates);
    }

    /// <summary>当前状态。</summary>
    public ContextHandoffState CurrentState => _machine.CurrentState;

    /// <summary>是否已到达本次事件的终点状态。</summary>
    public bool IsTerminal => _machine.IsTerminalState();

    /// <summary>按迁移表尝试迁移到目标状态；非法迁移返回 false 并保持原状态。</summary>
    /// <param name="target">目标状态。</param>
    /// <returns>迁移成功返回 true。</returns>
    public bool TryTransitionTo(ContextHandoffState target) => _machine.TryTransitionTo(target);

    private static FrozenDictionary<ContextHandoffState, FrozenSet<ContextHandoffState>> CreateTransitions() =>
        new Dictionary<ContextHandoffState, FrozenSet<ContextHandoffState>> {
            [ContextHandoffState.Legacy] = new HashSet<ContextHandoffState> {
                ContextHandoffState.HandoffWriting,
                ContextHandoffState.ShadowRecorded,
                ContextHandoffState.LegacyCompacted,
                ContextHandoffState.Rejected,
            }.ToFrozenSet(),
            [ContextHandoffState.HandoffWriting] = new HashSet<ContextHandoffState> {
                ContextHandoffState.WindowSwitched,
                ContextHandoffState.LegacyCompacted,
                ContextHandoffState.Rejected,
            }.ToFrozenSet(),
            [ContextHandoffState.WindowSwitched] = new HashSet<ContextHandoffState> {
                ContextHandoffState.ActiveWithArchive,
                ContextHandoffState.ActiveNoArchive,
                ContextHandoffState.Rejected,
            }.ToFrozenSet(),
            [ContextHandoffState.ShadowRecorded] = new HashSet<ContextHandoffState>().ToFrozenSet(),
            [ContextHandoffState.LegacyCompacted] = new HashSet<ContextHandoffState>().ToFrozenSet(),
            [ContextHandoffState.ActiveWithArchive] = new HashSet<ContextHandoffState>().ToFrozenSet(),
            [ContextHandoffState.ActiveNoArchive] = new HashSet<ContextHandoffState>().ToFrozenSet(),
            [ContextHandoffState.Rejected] = new HashSet<ContextHandoffState>().ToFrozenSet(),
        }.ToFrozenDictionary();
}
