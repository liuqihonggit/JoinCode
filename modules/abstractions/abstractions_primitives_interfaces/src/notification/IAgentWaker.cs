namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 后台事件类别 — 决定冷却与后续分层策略（ADR 0171）
/// </summary>
public enum WakeReason {
    /// <summary>工具到达告警阈值</summary>
    ToolWarning,
    /// <summary>工具到达杀死阈值</summary>
    ToolKilled,
    /// <summary>后台子代理完成</summary>
    AgentCompleted,
    /// <summary>后台子代理失败</summary>
    AgentFailed,
    /// <summary>后台 shell 任务结束（到期交权后仍在后台跑的命令跑完了）</summary>
    BackgroundTaskCompleted,
    /// <summary>用户在前台手动关闭了后台任务（面板/按钮），主代理必须知道它不会再出结果</summary>
    BackgroundTaskCancelled,
    /// <summary>工具即将越过硬上限 — 兜底终止前的二次确认，可用续期动作救回来（ADR 0172）</summary>
    ToolHardLimit,
    /// <summary>子代理越过提示阈值仍在运行 — 交权给主代理决策，执行层不自动终止（ADR 0172）</summary>
    SubAgentExpired,
}

/// <summary>
/// 一次唤醒投递的结果 — 供生产点与观测计数使用（ADR 0171）
/// </summary>
public enum WakeOutcome {
    /// <summary>会话空闲，已开出一轮 wakeup turn</summary>
    StartedTurn,
    /// <summary>会话已有在途轮次：不重复投递，交由轮内注入 / 步首排空消费</summary>
    RunningNoop,
    /// <summary>同类事件落在冷却窗口内，丢弃</summary>
    Throttled,
    /// <summary>该会话没有注册唤醒目标（宿主未接线）</summary>
    NoTarget,
    /// <summary>宿主拒绝开轮或抛出</summary>
    Rejected,
}

/// <summary>
/// 唤醒目标 — 由宿主（TUI/GUI）按会话注册，声明"这个会话现在能不能开一轮"（ADR 0171）
/// <para>宿主只暴露开轮能力；轮内注入仍走 ISteerInputMailbox，避免两条路径重复投递。</para>
/// </summary>
public interface IAgentWakeTarget {
    /// <summary>该会话当前是否有轮次在跑</summary>
    /// <param name="sessionId">会话 ID</param>
    bool IsTurnRunning(SessionId sessionId);

    /// <summary>空闲时开一轮，把文本作为该轮输入</summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="text">作为该轮输入的文本</param>
    /// <returns>受理返回 true；宿主拒绝或不可用返回 false</returns>
    bool TryStartTurn(SessionId sessionId, string text);
}

/// <summary>
/// 唤醒目标注册表 — 宿主按会话登记/注销，投递方按会话寻址（ADR 0171）
/// </summary>
public interface IAgentWakeTargetRegistry {
    /// <summary>登记会话的唤醒目标（同会话后登记者覆盖前者）</summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="target">宿主侧的唤醒目标</param>
    void Register(SessionId sessionId, IAgentWakeTarget target);

    /// <summary>注销会话的唤醒目标</summary>
    /// <param name="sessionId">会话 ID</param>
    void Unregister(SessionId sessionId);

    /// <summary>该会话是否已登记唤醒目标</summary>
    /// <param name="sessionId">会话 ID</param>
    bool HasTarget(SessionId sessionId);
}

/// <summary>
/// 后台事件唤醒器 — 生产点（子代理完成 / 工具超时）把事件投递给会话，会话空闲则开一轮（ADR 0171）
/// <para>
/// 语义边界：只在"没有在途轮次"时起作用。轮次运行中返回 <see cref="WakeOutcome.RunningNoop"/>，
/// 不重复投递 —— 轮内注入已由 ISteerInputMailbox 承担，步首排空已由 IAgentNotificationQueue 承担。
/// </para>
/// </summary>
public interface IAgentWaker {
    /// <summary>投递一次唤醒；调用方不等待结果也能继续（返回结果为观测用）</summary>
    /// <param name="sessionId">目标会话</param>
    /// <param name="reason">事件类别（用于冷却分档）</param>
    /// <param name="text">注入该轮的文本</param>
    /// <param name="ct">取消令牌</param>
    Task<WakeOutcome> WakeAsync(SessionId sessionId, WakeReason reason, string text, CancellationToken ct = default);

    /// <summary>投递计数快照 — posted/started/running-noop/throttled/no-target/rejected</summary>
    AgentWakeStats GetStats();
}

/// <summary>
/// 唤醒投递计数 — 无这三个数就无法判断唤醒是否真的生效（ADR 0171 观测要求）
/// </summary>
/// <param name="StartedTurn">成功开出 wakeup turn 的次数</param>
/// <param name="RunningNoop">轮次在跑、按设计不投递的次数</param>
/// <param name="Throttled">被冷却窗口丢弃的次数</param>
/// <param name="NoTarget">无宿主唤醒目标的次数</param>
/// <param name="Rejected">宿主拒绝或抛出的次数</param>
public sealed record AgentWakeStats(long StartedTurn, long RunningNoop, long Throttled, long NoTarget, long Rejected);
