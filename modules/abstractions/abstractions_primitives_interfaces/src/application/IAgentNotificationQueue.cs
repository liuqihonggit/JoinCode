namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 代理通知队列 — 对齐 TS messageQueueManager + enqueuePendingNotification
/// 后台代理完成时入队，Query 循环 drain 时消费。
/// <para>
/// DSG058：队列不是纯事件流 —— 系统通知分「断言」与「事实」两类。
/// 断言（"它还在跑"）只在仍然为真时有意义，同键可被更高优先级的通知覆盖；
/// 事实（"它结束了 / 结果是什么"）永不丢失、不互相覆盖。
/// </para>
/// </summary>
public interface IAgentNotificationQueue {
    /// <summary>
    /// 入队一条事实通知（旧签名）— 等价于 <see cref="EnqueueNotice"/> 传 <c>key=null</c>、
    /// <see cref="NoticeKind.Fact"/>：永远追加，不参与覆盖。
    /// </summary>
    /// <param name="parentAgentId">父代理 ID（null 表示主线程）。</param>
    /// <param name="notificationXml">通知 XML 内容。</param>
    void Enqueue(AgentId? parentAgentId, string notificationXml);

    /// <summary>
    /// 入队一条带身份的系统通知（DSG058）— 同一 <paramref name="key"/> 的断言在出队压实时只留最高优先级；
    /// 同键事实到达后，出队时作废该键全部断言，并把被覆盖条数记进 <see cref="QueuedNotification.Superseded"/>。
    /// </summary>
    /// <param name="parentAgentId">父代理 ID（null 表示主线程）。</param>
    /// <param name="notificationXml">通知 XML 内容。</param>
    /// <param name="key">通知身份（如 <c>pid:4242</c> / <c>task:local_bash_x</c>）；null 表示只追加。</param>
    /// <param name="kind">通知类别。</param>
    /// <param name="handle">可读句柄（任务 id / PID），供 drain 时复核"断言是否仍为真"。</param>
    void EnqueueNotice(
        AgentId? parentAgentId, string notificationXml, string? key, NoticeKind kind, string? handle = null);

    /// <summary>
    /// 出队所有待处理通知（Query 循环 drain 时调用）
    /// </summary>
    /// <param name="currentAgentId">当前代理 ID（null 表示主线程），只返回发给此代理的通知</param>
    IReadOnlyList<QueuedNotification> DequeueAll(AgentId? currentAgentId = null);

    /// <summary>
    /// 是否有待处理通知
    /// </summary>
    bool HasPendingNotifications { get; }

    /// <summary>
    /// 待处理通知总条数（跨全部目标桶）— 看门狗据邮箱深度判断积压程度。
    /// </summary>
    int PendingCount { get; }
}

/// <summary>
/// 系统通知类别 — 枚举顺序即优先级（越大越"新"）。
/// </summary>
public enum NoticeKind {
    /// <summary>进度（"仍在跑，已完成 40%"）。</summary>
    Progress = 0,
    /// <summary>超时告警（"已越过 60s，是否取消/继续"）。</summary>
    Warning = 1,
    /// <summary>到期待决（"已到超时阈值，未收到决定"）。</summary>
    Expired = 2,
    /// <summary>硬上限（"再不处理将被终止"）。</summary>
    HardLimit = 3,
    /// <summary>事实（完成/失败/取消/结果）— 终态，作废同键断言。</summary>
    Fact = 4,
}

/// <summary>
/// 队列中的通知条目
/// </summary>
public sealed record QueuedNotification {
    /// <summary>获取通知 XML 内容。</summary>
    public required string Xml { get; init; }
    /// <summary>获取目标代理标识。</summary>
    public AgentId? TargetAgentId { get; init; }
    /// <summary>获取入队时间。</summary>
    public DateTime EnqueuedAt { get; init; } = DateTime.UtcNow;

    /// <summary>通知身份 — 同键断言可覆盖；null 表示只追加（旧签名/子代理通知）。</summary>
    public string? Key { get; init; }

    /// <summary>通知类别。</summary>
    public NoticeKind Kind { get; init; } = NoticeKind.Fact;

    /// <summary>可读句柄（任务 id / PID / 子代理 id）— drain 时用它复核断言是否仍为真。</summary>
    public string? Handle { get; init; }

    /// <summary>本条所在键在出队压实时被压掉的通知条数（诊断用）。</summary>
    public int Superseded { get; init; }
}
