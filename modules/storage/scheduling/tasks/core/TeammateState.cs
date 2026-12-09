namespace Core.Scheduling.Tasks;

/// <summary>
/// teammate 运行时状态 — 持有 Agent 实例、生命周期 CTS、上下文与运行时计数。
/// </summary>
public sealed class TeammateState {
    /// <summary>Agent 实例。</summary>
    public required IAgent Agent { get; init; }
    /// <summary>生命周期取消令牌源 — 控制 teammate 整体生命周期。</summary>
    public required CancellationTokenSource LifecycleCts { get; init; }
    /// <summary>teammate 元信息 — 团队、颜色、会话等元数据。</summary>
    public required TeammateMeta TeammateMeta { get; init; }
    /// <summary>是否空闲。</summary>
    public bool IsIdle { get; set; }
    /// <summary>最后一次结果,可选。</summary>
    public string? LastResult { get; set; }
    /// <summary>对话轮次计数。</summary>
    public int TurnCount { get; set; }
    /// <summary>
    /// 任务描述 — 来自 <see cref="InProcessTeammateDefinition.Task"/>，供 snapshot 暴露给 GUI 渲染子会话标题。
    /// </summary>
    public string Task { get; init; } = string.Empty;
    /// <summary>
    /// 当前 per-turn work 的 CTS — Interrupt 时只 cancel 此 CTS 中断当前 work，不杀 lifecycle。
    /// 由循环体在 work 开始前设置、结束后清空；InterruptTeammateAsync 读取并 cancel。
    /// 由 Actor Consumer 线程独占访问，无需锁。
    /// </summary>
    public CancellationTokenSource? CurrentWorkCts { get; set; }
}
