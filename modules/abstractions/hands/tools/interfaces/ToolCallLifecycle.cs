namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 一次工具调用的位置（ADR 0220）—— 与"工具本体是什么"无关，只描述这一次调用走到哪了。
/// <para>前两相（<see cref="Declared"/> / <see cref="ForegroundWaiting"/>）与 <see cref="Offloaded"/>
/// 都属于 <c>ToolTaskStatus.Running</c>；状态词的分工见 <see cref="ToolCallLifecycle.ToTaskStatus"/>。</para>
/// </summary>
public enum ToolCallPhase {
    /// <summary>已解析出执行位与预算，尚未开始执行。</summary>
    Declared,

    /// <summary>前台正在等待结果（control / sync 无预算；bounded 带预算）。</summary>
    ForegroundWaiting,

    /// <summary>已交给托管容器，前台不再等待（backend 起即如此；bounded 到点转过来）。</summary>
    Offloaded,

    /// <summary>正常返回（终态）。</summary>
    Completed,

    /// <summary>执行抛错（终态）。</summary>
    Failed,

    /// <summary>被取消（终态）。</summary>
    Cancelled,

    /// <summary>宿主退出，结果无人接收（终态）。</summary>
    Abandoned
}

/// <summary>
/// 作用在调用生命周期上的语义操作 —— 唯一真相源是 <see cref="ToolCallLifecycle"/> 的迁移表。
/// <para>刻意不叫 <c>Admit(control/sync/bounded/backend)</c>：执行位是静态分类（ADR 0173），
/// 由调用方翻译成"前台等"或"直接托管"两条边，状态机本身不认识执行位。</para>
/// </summary>
public enum ToolCallOperation {
    /// <summary>进入前台等待（control / sync / bounded）。</summary>
    AdmitForeground,

    /// <summary>直接进入托管（backend，或无容器的兜底路径之外的正规后台）。</summary>
    AdmitOffloaded,

    /// <summary>拿到结果。</summary>
    Complete,

    /// <summary>执行抛错。</summary>
    Fail,

    /// <summary>前台预算到期，转交托管容器（不取消、不重跑）。</summary>
    ExceedBudget,

    /// <summary>主动取消（用户 / 会话收尾）。</summary>
    Cancel,

    /// <summary>宿主退出，结果无人接收。</summary>
    Abandon
}

/// <summary>迁移键 —— 显式命名，禁止元组裸传（ADR 0040）。</summary>
/// <param name="From">起始相位。</param>
/// <param name="Operation">语义操作。</param>
public readonly record struct ToolCallTransitionKey(ToolCallPhase From, ToolCallOperation Operation);

/// <summary>
/// 一次调用的终态载荷 —— 与相位一起构成"为什么停"的唯一记录。
/// </summary>
/// <param name="Phase">终态相位。</param>
/// <param name="Result">终态结果（取消可能为空）。</param>
/// <param name="Error">失败摘要；非失败为空。</param>
/// <param name="FinishedAt">终态写入时间。</param>
/// <param name="ActiveAtFinishMs">写入时的活跃累计毫秒（未接活跃时钟为 0）。</param>
/// <param name="SuspendedAtFinishMs">写入时的挂起累计毫秒（未接活跃时钟为 0）。</param>
public sealed record ToolCallTerminal(
    ToolCallPhase Phase,
    ToolResult? Result,
    string? Error,
    DateTimeOffset FinishedAt,
    long ActiveAtFinishMs = 0,
    long SuspendedAtFinishMs = 0);

/// <summary>
/// 工具调用生命周期状态机（ADR 0220）—— "这次调用会不会卡住前台"的可断言载体。
/// <para>存在理由：改造前这件事散在三处（<c>QueryEngine</c> 的 if 分支、<c>ToolTaskEntry</c> 的 CAS、
/// <c>ToolResultState.Pending</c> 的文本约定），既无法审计也无法阻止"已取消又完成""前台结果与回灌双投"。
/// 所有迁移都查同一张语义操作表：非终态走 <see cref="TryTransit"/>，终态走 <see cref="TryCommit"/>；
/// 非法边直接落空并留 <c>[TOOL-STATE]</c> 诊断。</para>
/// <para>线程模型：终态以"先写者胜"提交（终态载荷 CAS），非终态迁移以相位 CAS 提交。
/// 因此 <c>Cancel</c> 与 <c>Complete</c> 并发时只有一个赢家，另一方拿到 false —— 调用方据此决定是否回灌。</para>
/// </summary>
public sealed class ToolCallLifecycle {
    private static readonly FrozenDictionary<ToolCallTransitionKey, ToolCallPhase> Transitions = BuildTransitions();
    private static readonly FrozenDictionary<ToolCallOperation, ToolCallPhase> ForegroundAdmissions = new Dictionary<ToolCallOperation, ToolCallPhase> {
        [ToolCallOperation.AdmitForeground] = ToolCallPhase.ForegroundWaiting,
        [ToolCallOperation.AdmitOffloaded] = ToolCallPhase.Offloaded,
    }.ToFrozenDictionary();

    private int _phase;
    private ToolCallTerminal? _terminal;

    /// <summary>当前相位 —— 已有终态时恒为终态（终态一旦写入不可被相位覆盖）。</summary>
    public ToolCallPhase Phase => Volatile.Read(ref _terminal)?.Phase ?? (ToolCallPhase)Volatile.Read(ref _phase);

    /// <summary>是否已到终态。</summary>
    public bool IsTerminal => Volatile.Read(ref _terminal) is not null;

    /// <summary>终态载荷；未到终态为 null。</summary>
    public ToolCallTerminal? Terminal => Volatile.Read(ref _terminal);

    /// <summary>
    /// 进入执行 —— 前台等待或直接托管，二选一；重复 Admit 返回 false。
    /// </summary>
    /// <param name="operation"><see cref="ToolCallOperation.AdmitForeground"/> 或 <see cref="ToolCallOperation.AdmitOffloaded"/>。</param>
    /// <returns>迁移成功返回 true。</returns>
    public bool Admit(ToolCallOperation operation) {
        if (!ForegroundAdmissions.ContainsKey(operation)) {
            Diag.WriteLine($"[TOOL-STATE] 非法 Admit 操作 {operation}（状态机单源：ToolCallLifecycle）");
            return false;
        }
        return TryTransit(operation);
    }

    /// <summary>前台预算到期 —— 转交托管容器，不取消也不重跑。</summary>
    /// <returns>迁移成功返回 true；已到终态返回 false（调用方应改用终态结果）。</returns>
    public bool TryExceedBudget() => TryTransit(ToolCallOperation.ExceedBudget);

    /// <summary>记录正常完成。</summary>
    /// <param name="result">工具结果。</param>
    /// <param name="finishedAt">完成时间。</param>
    /// <param name="activeAtFinishMs">活跃累计毫秒（可空）。</param>
    /// <param name="suspendedAtFinishMs">挂起累计毫秒（可空）。</param>
    /// <returns>本次是否抢到了终态。</returns>
    public bool TryComplete(ToolResult result, DateTimeOffset finishedAt, long activeAtFinishMs = 0, long suspendedAtFinishMs = 0) =>
        TryCommit(new ToolCallTerminal(ToolCallPhase.Completed, result, null, finishedAt, activeAtFinishMs, suspendedAtFinishMs));

    /// <summary>记录失败。</summary>
    /// <param name="result">失败结果（异常传播路径可能还没有结果对象，可空）。</param>
    /// <param name="error">异常摘要。</param>
    /// <param name="finishedAt">失败时间。</param>
    /// <param name="activeAtFinishMs">活跃累计毫秒（可空）。</param>
    /// <param name="suspendedAtFinishMs">挂起累计毫秒（可空）。</param>
    /// <returns>本次是否抢到了终态。</returns>
    public bool TryFail(ToolResult? result, string error, DateTimeOffset finishedAt, long activeAtFinishMs = 0, long suspendedAtFinishMs = 0) =>
        TryCommit(new ToolCallTerminal(ToolCallPhase.Failed, result, error, finishedAt, activeAtFinishMs, suspendedAtFinishMs));

    /// <summary>记录取消 —— 先写者胜，已完成的任务不会被改写成取消。</summary>
    /// <param name="result">取消时返回的结果（可为空）。</param>
    /// <param name="finishedAt">取消时间。</param>
    /// <param name="activeAtFinishMs">活跃累计毫秒（可空）。</param>
    /// <param name="suspendedAtFinishMs">挂起累计毫秒（可空）。</param>
    /// <returns>本次是否抢到了终态。</returns>
    public bool TryCancel(ToolResult? result, DateTimeOffset finishedAt, long activeAtFinishMs = 0, long suspendedAtFinishMs = 0) =>
        TryCommit(new ToolCallTerminal(ToolCallPhase.Cancelled, result, null, finishedAt, activeAtFinishMs, suspendedAtFinishMs));

    /// <summary>记录宿主退出、结果无人接收。</summary>
    /// <param name="finishedAt">放弃时间。</param>
    /// <returns>本次是否抢到了终态。</returns>
    public bool TryAbandon(DateTimeOffset finishedAt) =>
        TryCommit(new ToolCallTerminal(ToolCallPhase.Abandoned, null, null, finishedAt));

    /// <summary>
    /// 对外五态投影 —— 宿主 / GUI / <c>tool_task_list</c> 的契约值（ADR 0173 P5b）不变。
    /// </summary>
    /// <returns><see cref="ToolTaskStatus"/>。</returns>
    public ToolTaskStatus ToTaskStatus() => Phase switch {
        ToolCallPhase.Completed => ToolTaskStatus.Completed,
        ToolCallPhase.Failed => ToolTaskStatus.Failed,
        ToolCallPhase.Cancelled => ToolTaskStatus.Cancelled,
        ToolCallPhase.Abandoned => ToolTaskStatus.Abandoned,
        _ => ToolTaskStatus.Running
    };

    /// <summary>
    /// 模型侧结果状态投影 —— <c>Pending</c> 只允许从 <see cref="ToolCallPhase.Offloaded"/> 出。
    /// </summary>
    /// <returns><see cref="ToolResultState"/>。</returns>
    public ToolResultState ToResultState() =>
        Phase == ToolCallPhase.Offloaded ? ToolResultState.Pending : ToolResultState.Completed;

    /// <summary>非终态迁移 —— 相位 CAS，失败说明已被别的线程推进。</summary>
    private bool TryTransit(ToolCallOperation operation) {
        // 终态一旦提交就不能再被任何非终态迁移改写；先检查可关闭终态写入与相位写入之间的窄窗口。
        if (Volatile.Read(ref _terminal) is not null) {
            return false;
        }
        var from = (ToolCallPhase)Volatile.Read(ref _phase);
        if (!Transitions.TryGetValue(new ToolCallTransitionKey(from, operation), out var to)) {
            Diag.WriteLine($"[TOOL-STATE] 非法迁移 {from} -{operation}->（状态机单源：ToolCallLifecycle）");
            return false;
        }
        if (Interlocked.CompareExchange(ref _phase, (int)to, (int)from) != (int)from) {
            return false;
        }
        Diag.WriteLine($"[TOOL-STATE] {from}->{to} op={operation}");
        return true;
    }

    /// <summary>终态迁移 —— 终态载荷 CAS（先写者胜），成功后才把相位钉到终态。</summary>
    private bool TryCommit(ToolCallTerminal terminal) {
        if (Volatile.Read(ref _terminal) is not null) {
            return false;
        }
        var from = (ToolCallPhase)Volatile.Read(ref _phase);
        if (!Transitions.TryGetValue(new ToolCallTransitionKey(from, OperationOf(terminal.Phase)), out _)) {
            Diag.WriteLine($"[TOOL-STATE] 非法迁移 {from} ->{terminal.Phase}（状态机单源：ToolCallLifecycle）");
            return false;
        }
        if (Interlocked.CompareExchange(ref _terminal, terminal, null) is not null) {
            return false;
        }
        Volatile.Write(ref _phase, (int)terminal.Phase);
        Diag.WriteLine($"[TOOL-STATE] {from}->{terminal.Phase}");
        return true;
    }

    private static ToolCallOperation OperationOf(ToolCallPhase phase) => phase switch {
        ToolCallPhase.Completed => ToolCallOperation.Complete,
        ToolCallPhase.Failed => ToolCallOperation.Fail,
        ToolCallPhase.Cancelled => ToolCallOperation.Cancel,
        _ => ToolCallOperation.Abandon
    };

    /// <summary>
    /// 语义操作表 —— 唯一真相源；改动必须同时改 ADR 0220 §3 的迁移表。
    /// </summary>
    private static FrozenDictionary<ToolCallTransitionKey, ToolCallPhase> BuildTransitions() {
        var table = new Dictionary<ToolCallTransitionKey, ToolCallPhase> {
            [Key(ToolCallPhase.Declared, ToolCallOperation.AdmitForeground)] = ToolCallPhase.ForegroundWaiting,
            [Key(ToolCallPhase.Declared, ToolCallOperation.AdmitOffloaded)] = ToolCallPhase.Offloaded,

            [Key(ToolCallPhase.ForegroundWaiting, ToolCallOperation.Complete)] = ToolCallPhase.Completed,
            [Key(ToolCallPhase.ForegroundWaiting, ToolCallOperation.Fail)] = ToolCallPhase.Failed,
            [Key(ToolCallPhase.ForegroundWaiting, ToolCallOperation.Cancel)] = ToolCallPhase.Cancelled,
            [Key(ToolCallPhase.ForegroundWaiting, ToolCallOperation.ExceedBudget)] = ToolCallPhase.Offloaded,

            [Key(ToolCallPhase.Offloaded, ToolCallOperation.Complete)] = ToolCallPhase.Completed,
            [Key(ToolCallPhase.Offloaded, ToolCallOperation.Fail)] = ToolCallPhase.Failed,
            [Key(ToolCallPhase.Offloaded, ToolCallOperation.Cancel)] = ToolCallPhase.Cancelled,
            [Key(ToolCallPhase.Offloaded, ToolCallOperation.Abandon)] = ToolCallPhase.Abandoned,
        };
        return table.ToFrozenDictionary();
    }

    private static ToolCallTransitionKey Key(ToolCallPhase from, ToolCallOperation operation) => new(from, operation);
}
