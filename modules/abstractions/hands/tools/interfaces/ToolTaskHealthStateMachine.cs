namespace JoinCode.Abstractions.Tools;

/// <summary>后台任务健康状态 —— 与工具调用终态分离，专门描述“还在跑但可能卡住”。</summary>
public enum ToolTaskHealthState {
    /// <summary>正常推进。</summary>
    Running,
    /// <summary>超过怀疑阈值，等待诊断。</summary>
    Suspect,
    /// <summary>正在收集诊断证据。</summary>
    Diagnosing,
    /// <summary>超过升级阈值，需要 AI/用户介入。</summary>
    Escalated,
}

/// <summary>健康状态迁移操作。</summary>
public enum ToolTaskHealthOperation {
    MarkSuspect,
    Diagnose,
    Escalate,
}

/// <summary>
/// 后台任务健康状态机 —— 入口 Running，出口 Escalated（由调用方随后取消/换工具/升级）。
/// <para>只描述健康态，不替代 <see cref="ToolCallLifecycle"/> 的执行终态。</para>
/// </summary>
public sealed class ToolTaskHealthStateMachine {
    private static readonly FrozenDictionary<ToolTaskHealthTransition, ToolTaskHealthState> Transitions =
        new Dictionary<ToolTaskHealthTransition, ToolTaskHealthState> {
            [new(ToolTaskHealthState.Running, ToolTaskHealthOperation.MarkSuspect)] = ToolTaskHealthState.Suspect,
            [new(ToolTaskHealthState.Suspect, ToolTaskHealthOperation.Diagnose)] = ToolTaskHealthState.Diagnosing,
            [new(ToolTaskHealthState.Diagnosing, ToolTaskHealthOperation.Escalate)] = ToolTaskHealthState.Escalated,
        }.ToFrozenDictionary();

    private int _phase;

    /// <summary>当前健康态。</summary>
    public ToolTaskHealthState Phase => (ToolTaskHealthState)Volatile.Read(ref _phase);

    /// <summary>按语义操作迁移；非法迁移返回 false。</summary>
    public bool TryTransit(ToolTaskHealthOperation operation) {
        var from = (ToolTaskHealthState)Volatile.Read(ref _phase);
        if (!Transitions.TryGetValue(new ToolTaskHealthTransition(from, operation), out var next))
            return false;

        return Interlocked.CompareExchange(ref _phase, (int)next, (int)from) == (int)from;
    }

    private readonly record struct ToolTaskHealthTransition(
        ToolTaskHealthState From, ToolTaskHealthOperation Operation);
}