namespace Core.Query.Perception;

/// <summary>
/// 看门狗恢复执行器 — 只对「升级态 + 幂等分类为只读 + 尝试次数未达上限」的卡住任务做一次「取消并重启」（ADR 0225）。
/// <para>写入/未知/外部组只保留建议，执行权仍在 AI/用户；重启出的新任务继承同一启动上下文与进度汇点，
/// 并经回调重新登记完成回灌，避免新任务结果无人接收。</para>
/// </summary>
public sealed class ToolTaskRecoveryExecutor {
    private readonly IToolTaskHost _host;
    private readonly Action<ToolTaskHandle, string, string?>? _onRestarted;
    private readonly int _maxAttempts;

    /// <summary>DI 友好构造函数 — 最大尝试次数读取 FeatureFlagCatalog 默认值，重启完成回调由 <c>TryRecover</c> 传入。</summary>
    /// <param name="host">工具任务宿主。</param>
    public ToolTaskRecoveryExecutor(IToolTaskHost host)
        : this(host, FeatureFlagCatalog.GetInt("PerceptionSession.WatchdogRecoveryMaxAttempts")) { }

    /// <summary>构造函数。</summary>
    /// <param name="host">工具任务宿主。</param>
    /// <param name="maxAttempts">最大尝试次数（含首次；小于 1 按 1 处理）。</param>
    /// <param name="onRestarted">新任务启动后的回调（新句柄、工具名、会话 id）— 用于重新登记完成唤醒。</param>
    public ToolTaskRecoveryExecutor(
        IToolTaskHost host, int maxAttempts, Action<ToolTaskHandle, string, string?>? onRestarted = null) {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _maxAttempts = Math.Max(1, maxAttempts);
        _onRestarted = onRestarted;
    }

    /// <summary>判断并执行一次自动恢复；未触发或宿主不可重启时返回 null。</summary>
    /// <param name="snapshot">看门狗看到的当前任务快照。</param>
    /// <param name="onRestarted">重启完成回调（构造时未提供回调时使用；构造回调优先，避免重复回灌）。</param>
    public ToolTaskHandle? TryRecover(
        ToolTaskSnapshot snapshot, Action<ToolTaskHandle, string, string?>? onRestarted = null) {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Status is not ToolTaskStatus.Running)
            return null;
        if (snapshot.Attempt >= _maxAttempts)
            return null;
        if (ToolTaskRecoveryAdvisor.Recommend(snapshot, ToolTaskHealthState.Escalated) is not ToolTaskRecoveryAction.Retry)
            return null;
        if (ToolTaskRecoveryAdvisor.Classify(snapshot) is not ToolTaskIdempotencyClass.ReadOnly)
            return null;

        var restarted = _host.TryRestart(snapshot.TaskId);
        if (restarted is null)
            return null;

        (_onRestarted ?? onRestarted)?.Invoke(restarted, snapshot.ToolName, snapshot.SessionId?.Value);
        return restarted;
    }
}