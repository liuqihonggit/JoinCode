namespace Core.Query;

/// <summary>
/// 转换键 — 显式命名，禁止用元组裸传（ADR 0040）。
/// </summary>
/// <param name="From">起始阶段。</param>
/// <param name="Operation">语义操作。</param>
public readonly record struct QueryLoopTransitionKey(QueryLoopPhase From, QueryLoopOperation Operation);

/// <summary>
/// ReAct 循环状态机 — 语义操作表为唯一真相源（ADR 0216 / TASK285）。
/// <para>
/// 只承载控制流阶段，不承载业务计数器（收尾裁决仍由 <c>RoundGateSession</c> 负责）。
/// 状态迁移必须经 <see cref="Transit"/>，非法迁移直接抛错，避免散落赋值静默漂移。
/// </para>
/// </summary>
public sealed class QueryLoopStateMachine {
    private static readonly FrozenDictionary<QueryLoopTransitionKey, QueryLoopPhase> Transitions = BuildTransitions();

    /// <summary>当前阶段。</summary>
    public QueryLoopPhase Current { get; private set; } = QueryLoopPhase.None;

    /// <summary>是否处于终态（不可再迁出）。</summary>
    public bool IsTerminal => Current is QueryLoopPhase.Completed or QueryLoopPhase.Failed or QueryLoopPhase.Cancelled;

    /// <summary>
    /// 执行一次语义操作并返回新阶段。
    /// </summary>
    /// <param name="operation">语义操作。</param>
    /// <returns>迁移后的阶段。</returns>
    /// <exception cref="InvalidOperationException">当前阶段不允许该操作。</exception>
    public QueryLoopPhase Transit(QueryLoopOperation operation) {
        var from = Current;
        if (!Transitions.TryGetValue(new QueryLoopTransitionKey(from, operation), out var to)) {
            throw new InvalidOperationException(
                $"非法 ReAct 循环迁移：{from} -{operation}->（状态机单源：QueryLoopStateMachine）");
        }

        Current = to;
        Diag.WriteLine($"[LOOP-STATE] {from}->{to} op={operation}");
        return to;
    }

    /// <summary>
    /// 构建语义操作表 — 唯一真相源；所有合法边都必须有生产调用者。
    /// </summary>
    /// <returns>转换表。</returns>
    private static FrozenDictionary<QueryLoopTransitionKey, QueryLoopPhase> BuildTransitions() {
        var table = new Dictionary<QueryLoopTransitionKey, QueryLoopPhase> {
            [Key(QueryLoopPhase.None, QueryLoopOperation.BeginQuery)] = QueryLoopPhase.Perceiving,

            [Key(QueryLoopPhase.Perceiving, QueryLoopOperation.PerceptionCompleted)] = QueryLoopPhase.Reasoning,
            [Key(QueryLoopPhase.Perceiving, QueryLoopOperation.Fail)] = QueryLoopPhase.Failed,
            [Key(QueryLoopPhase.Perceiving, QueryLoopOperation.Cancel)] = QueryLoopPhase.Cancelled,

            [Key(QueryLoopPhase.Reasoning, QueryLoopOperation.ResponseWithToolCalls)] = QueryLoopPhase.Acting,
            [Key(QueryLoopPhase.Reasoning, QueryLoopOperation.ResponseWithoutToolCalls)] = QueryLoopPhase.Finalizing,
            [Key(QueryLoopPhase.Reasoning, QueryLoopOperation.Retry)] = QueryLoopPhase.Reasoning,
            [Key(QueryLoopPhase.Reasoning, QueryLoopOperation.NextIteration)] = QueryLoopPhase.Perceiving,
            [Key(QueryLoopPhase.Reasoning, QueryLoopOperation.Fail)] = QueryLoopPhase.Failed,
            [Key(QueryLoopPhase.Reasoning, QueryLoopOperation.Cancel)] = QueryLoopPhase.Cancelled,

            [Key(QueryLoopPhase.Acting, QueryLoopOperation.ToolsCompleted)] = QueryLoopPhase.Observing,
            [Key(QueryLoopPhase.Acting, QueryLoopOperation.Fail)] = QueryLoopPhase.Failed,
            [Key(QueryLoopPhase.Acting, QueryLoopOperation.Cancel)] = QueryLoopPhase.Cancelled,

            [Key(QueryLoopPhase.Observing, QueryLoopOperation.ObservationCompleted)] = QueryLoopPhase.Perceiving,
            [Key(QueryLoopPhase.Observing, QueryLoopOperation.Fail)] = QueryLoopPhase.Failed,
            [Key(QueryLoopPhase.Observing, QueryLoopOperation.Cancel)] = QueryLoopPhase.Cancelled,

            [Key(QueryLoopPhase.Finalizing, QueryLoopOperation.StopBlocked)] = QueryLoopPhase.Perceiving,
            [Key(QueryLoopPhase.Finalizing, QueryLoopOperation.Complete)] = QueryLoopPhase.Completed,
            [Key(QueryLoopPhase.Finalizing, QueryLoopOperation.Fail)] = QueryLoopPhase.Failed,
            [Key(QueryLoopPhase.Finalizing, QueryLoopOperation.Cancel)] = QueryLoopPhase.Cancelled,
        };

        return table.ToFrozenDictionary();
    }

    /// <summary>构造转换键的短入口。</summary>
    private static QueryLoopTransitionKey Key(QueryLoopPhase from, QueryLoopOperation operation) => new(from, operation);
}