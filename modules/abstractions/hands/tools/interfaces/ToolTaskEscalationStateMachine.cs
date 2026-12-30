namespace JoinCode.Abstractions.Tools;

/// <summary>升级票据状态 — 看门狗升级后等待用户/AI 确认处置。</summary>
public enum ToolTaskEscalationState {
    /// <summary>未升级（无票据）。</summary>
    None,
    /// <summary>已升级，等待用户/AI 确认处置动作。</summary>
    AwaitingConfirmation,
    /// <summary>用户/AI 已确认处置动作。</summary>
    Confirmed,
    /// <summary>任务已终态，票据关单。</summary>
    Closed,
}

/// <summary>升级票据迁移操作。</summary>
public enum ToolTaskEscalationOperation {
    /// <summary>升级事件首次发生：None → AwaitingConfirmation。</summary>
    Raise,
    /// <summary>用户/AI 确认处置：AwaitingConfirmation → Confirmed。</summary>
    Confirm,
    /// <summary>任务终态关单：AwaitingConfirmation/Confirmed → Closed。</summary>
    Close,
}

/// <summary>
/// 升级票据状态机 — 与 <see cref="ToolTaskHealthStateMachine"/> 配对：健康态说明"可能卡住"，
/// 票据说明"升级后是否已被确认处置"（ADR 0225）。非法迁移返回 false。
/// </summary>
public sealed class ToolTaskEscalationStateMachine {
    private static readonly FrozenDictionary<ToolTaskEscalationTransition, ToolTaskEscalationState> Transitions =
        new Dictionary<ToolTaskEscalationTransition, ToolTaskEscalationState> {
            [new(ToolTaskEscalationState.None, ToolTaskEscalationOperation.Raise)] = ToolTaskEscalationState.AwaitingConfirmation,
            [new(ToolTaskEscalationState.AwaitingConfirmation, ToolTaskEscalationOperation.Confirm)] = ToolTaskEscalationState.Confirmed,
            [new(ToolTaskEscalationState.AwaitingConfirmation, ToolTaskEscalationOperation.Close)] = ToolTaskEscalationState.Closed,
            [new(ToolTaskEscalationState.Confirmed, ToolTaskEscalationOperation.Close)] = ToolTaskEscalationState.Closed,
        }.ToFrozenDictionary();

    private int _phase;
    private string? _confirmedAction;

    /// <summary>当前票据状态。</summary>
    public ToolTaskEscalationState Phase => (ToolTaskEscalationState)Volatile.Read(ref _phase);

    /// <summary>已确认的处置动作（如 <c>cancel</c> / <c>retry</c>）；未确认为 null。</summary>
    public string? ConfirmedAction => Volatile.Read(ref _confirmedAction);

    /// <summary>按语义操作迁移；非法迁移返回 false。</summary>
    /// <param name="operation">迁移操作。</param>
    public bool TryTransit(ToolTaskEscalationOperation operation) {
        var from = (ToolTaskEscalationState)Volatile.Read(ref _phase);
        if (!Transitions.TryGetValue(new ToolTaskEscalationTransition(from, operation), out var next))
            return false;

        return Interlocked.CompareExchange(ref _phase, (int)next, (int)from) == (int)from;
    }

    /// <summary>确认处置动作并进入 <see cref="ToolTaskEscalationState.Confirmed"/>；仅等待确认态可确认。</summary>
    /// <param name="action">确认的处置动作（非空，如 <c>cancel</c>）。</param>
    public bool TryConfirm(string action) {
        if (string.IsNullOrWhiteSpace(action))
            return false;
        if (!TryTransit(ToolTaskEscalationOperation.Confirm))
            return false;

        Volatile.Write(ref _confirmedAction, action);
        return true;
    }

    private readonly record struct ToolTaskEscalationTransition(
        ToolTaskEscalationState From, ToolTaskEscalationOperation Operation);
}

/// <summary>升级票据只读视图 — 任务 id、票据状态与已确认动作。</summary>
/// <param name="TicketId">票据号（形如 <c>escalation:tooltask-xxxxxxxx</c>）。</param>
/// <param name="TaskId">任务句柄。</param>
/// <param name="State">当前票据状态。</param>
/// <param name="ConfirmedAction">已确认的处置动作；未确认为 null。</param>
/// <param name="RaisedAt">升级发生时间。</param>
public sealed record ToolTaskEscalationTicket(
    TicketId TicketId, TaskId TaskId, ToolTaskEscalationState State, string? ConfirmedAction, DateTimeOffset RaisedAt);