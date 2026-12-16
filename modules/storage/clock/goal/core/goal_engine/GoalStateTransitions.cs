namespace Core.Goal;

/// <summary>
/// 目标状态机 — 语义操作（<see cref="GoalOperation"/>）到目标状态（<see cref="GoalStatus"/>）的唯一迁移表。
/// <para>边 = 操作：Start/Resume/Reset → Pursuing，Pause → Paused，MarkCompleted → Achieved，
/// MarkUnmet/Clear → Unmet，BudgetLimited 由预算耗尽进入。</para>
/// <para>位掩码表只回答“允许从哪到哪”；<see cref="Transit(GoalState, GoalOperation)"/> 按操作查目标并校验后写入，
/// 非法迁移抛异常且保持原状态。</para>
/// <para>Reset 是“同一目标回到第一步”的实例重置操作：状态回 Pursuing，并清空进度、评估与时间戳
/// （清哪些字段见 <see cref="ResetProgress"/>）。</para>
/// </summary>
public static class GoalStateTransitions {
    /// <summary>
    /// 状态转换位掩码表 — 索引为 (int)GoalStatus，值为目标状态位掩码。
    /// 替代 FrozenDictionary&lt;GoalStatus, FrozenSet&lt;GoalStatus&gt;&gt;，O(1) 数组索引 + 位运算无哈希查找。
    /// </summary>
    private static readonly int[] Transitions =
    [
        /* Pursuing=0 */ BitMask.Of(GoalStatus.Paused, GoalStatus.Achieved, GoalStatus.Unmet, GoalStatus.BudgetLimited, GoalStatus.Pursuing),
        /* Paused=1 */ BitMask.Of(GoalStatus.Pursuing, GoalStatus.Unmet),
        /* Achieved=2 */ BitMask.Of(GoalStatus.Pursuing, GoalStatus.Unmet),
        /* Unmet=3 */ BitMask.Of(GoalStatus.Pursuing, GoalStatus.Unmet),
        /* BudgetLimited=4 */ BitMask.Of(GoalStatus.Pursuing, GoalStatus.Unmet)
    ];

    /// <summary>
    /// 操作语义表 — 每个 <see cref="GoalOperation"/> 对应唯一目标状态，禁止调用方各自硬编码目标。
    /// </summary>
    public static GoalStatus TargetStatus(GoalOperation operation) => operation switch {
        GoalOperation.Start => GoalStatus.Pursuing,
        GoalOperation.Pause => GoalStatus.Paused,
        GoalOperation.Resume => GoalStatus.Pursuing,
        GoalOperation.Clear => GoalStatus.Unmet,
        GoalOperation.MarkCompleted => GoalStatus.Achieved,
        GoalOperation.MarkUnmet => GoalStatus.Unmet,
        GoalOperation.Reset => GoalStatus.Pursuing,
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "未知的目标生命周期操作")
    };

    /// <summary>
    /// 是否可从 current 转换到 target — 自环合法
    /// </summary>
    public static bool CanTransitionTo(GoalStatus current, GoalStatus target) {
        if (current == target) {
            return true;
        }

        return BitMask.Contains(Transitions[(int)current], target);
    }

    /// <summary>
    /// 按语义操作执行一次状态迁移 — 目标状态由 <see cref="TargetStatus"/> 决定；
    /// 非法迁移抛 <see cref="InvalidOperationException"/> 且保持原状态。
    /// </summary>
    /// <param name="state">目标状态对象。</param>
    /// <param name="operation">触发的生命周期操作（错误信息中自带语义名）。</param>
    /// <exception cref="InvalidOperationException">迁移不在合法转换表内。</exception>
    public static void Transit(GoalState state, GoalOperation operation) {
        ArgumentNullException.ThrowIfNull(state);
        var target = TargetStatus(operation);
        if (!CanTransitionTo(state.Status, target)) {
            throw new InvalidOperationException(
                $"[GoalState] 非法状态迁移 {state.Status} → {target}（操作: {operation}）");
        }
        state.Status = target;
    }

    /// <summary>
    /// 同一目标回到第一步：状态转回 Pursuing，清空轮数/Token/暂停时间/达成时间/最近评估/停滞告警时间。
    /// <para>保留 GoalId / Objective / Constraints / 预算；图节点进度由 GoalEngine 另行清空。</para>
    /// </summary>
    /// <param name="state">要重置的目标状态。</param>
    public static void ResetProgress(GoalState state) {
        ArgumentNullException.ThrowIfNull(state);
        Transit(state, GoalOperation.Reset);
        state.TurnsCompleted = 0;
        state.TokensUsed = 0;
        state.PausedAt = null;
        state.AchievedAt = null;
        state.LastEvaluation = null;
        state.StagnationAlertedAt = null;
    }

    /// <summary>
    /// 是否为终态 — Achieved/Unmet/BudgetLimited 为终态（可重新 Start 或 Reset 回到 Pursuing，但不可自动转出）
    /// </summary>
    public static bool IsTerminal(GoalStatus state) =>
        state is GoalStatus.Achieved or GoalStatus.Unmet or GoalStatus.BudgetLimited;
}