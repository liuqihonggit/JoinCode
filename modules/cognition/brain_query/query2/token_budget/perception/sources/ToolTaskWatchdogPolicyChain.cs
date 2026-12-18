namespace Core.Query.Perception;

/// <summary>看门狗判断结果 — 由具名策略链按顺序产出。</summary>
public enum ToolTaskWatchdogDecision {
    /// <summary>未命中阈值，继续正常观察。</summary>
    Healthy,
    /// <summary>超过怀疑阈值，建议 AI 查进度/证据。</summary>
    Suspect,
    /// <summary>超过升级阈值，建议检查进程/锁/邮箱/网络并决定取消或换工具。</summary>
    Escalate,
}

/// <summary>看门狗策略零件 — 每个策略只回答一个问题，按链式顺序组合。</summary>
public interface IToolTaskWatchdogPolicy {
    /// <summary>评估快照；不命中返回 <see cref="ToolTaskWatchdogDecision.Healthy"/>。</summary>
    ToolTaskWatchdogDecision Evaluate(ToolTaskSnapshot snapshot);
}

/// <summary>超过升级阈值 — 优先于 Suspect。</summary>
internal sealed class EscalateWatchdogPolicy(TimeSpan escalateAfter) : IToolTaskWatchdogPolicy {
    /// <inheritdoc />
    public ToolTaskWatchdogDecision Evaluate(ToolTaskSnapshot snapshot) =>
        snapshot.Elapsed >= escalateAfter ? ToolTaskWatchdogDecision.Escalate : ToolTaskWatchdogDecision.Healthy;
}

/// <summary>超过怀疑阈值 — 证据不足，先提示 AI 查进度。</summary>
internal sealed class SuspectWatchdogPolicy(TimeSpan suspectAfter) : IToolTaskWatchdogPolicy {
    /// <inheritdoc />
    public ToolTaskWatchdogDecision Evaluate(ToolTaskSnapshot snapshot) =>
        snapshot.Elapsed >= suspectAfter ? ToolTaskWatchdogDecision.Suspect : ToolTaskWatchdogDecision.Healthy;
}

/// <summary>看门狗策略链 — 顺序固定：升级优先，其次怀疑，最后健康。</summary>
public sealed class ToolTaskWatchdogPolicyChain {
    private readonly IReadOnlyList<IToolTaskWatchdogPolicy> _policies;

    /// <summary>按阈值组装策略链。</summary>
    public ToolTaskWatchdogPolicyChain(TimeSpan suspectAfter, TimeSpan escalateAfter) {
        _policies = [
            new EscalateWatchdogPolicy(escalateAfter),
            new SuspectWatchdogPolicy(suspectAfter),
        ];
    }

    /// <summary>返回首个非 Healthy 决策；全部不命中则 Healthy。</summary>
    public ToolTaskWatchdogDecision Evaluate(ToolTaskSnapshot snapshot) {
        foreach (var policy in _policies) {
            var decision = policy.Evaluate(snapshot);
            if (decision is not ToolTaskWatchdogDecision.Healthy)
                return decision;
        }

        return ToolTaskWatchdogDecision.Healthy;
    }
}