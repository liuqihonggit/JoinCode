namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 工具超时通知信息 — 传递给 IToolTimeoutNotifier（ADR 0153）
/// </summary>
/// <param name="ToolName">工具唯一描述名（如 "bash:dotnet build"）</param>
/// <param name="ProcessId">子进程 ID</param>
/// <param name="AgentId">启动此工具的子代理 ID（null=主代理）</param>
/// <param name="Elapsed">已运行时长（活跃口径 — 不含睡眠/挂起，ADR 0177）</param>
/// <param name="WarningThreshold">警报阈值</param>
/// <param name="KillThreshold">强制杀死阈值</param>
public sealed record ToolTimeoutInfo(
    string ToolName,
    int ProcessId,
    AgentId? AgentId,
    TimeSpan Elapsed,
    TimeSpan WarningThreshold,
    TimeSpan KillThreshold) {
    /// <summary>
    /// 工具所属会话 ID — 由生命周期条目带出，供监控循环（不在子代理作用域内）正确寻址（ADR 0171）
    /// <para>null 表示该条目没有归因信息（历史调用点或单元测试构造），此时消费方回退到作用域兜底。</para>
    /// </summary>
    public SessionId? SessionId { get; init; }

    /// <summary>
    /// 工具实例唯一键 — 同一命令并发多个实例时区分彼此（ADR 0171）
    /// </summary>
    public string? InstanceId { get; init; }

    /// <summary>
    /// 后台任务句柄 — 命令已转后台时携带，宿主据此直接调 shell_background_cancel 终止（ADR 0172 终止面）
    /// <para>null 表示仍在前台执行或尚未登记到后台任务注册表。</para>
    /// </summary>
    public string? BackgroundTaskId { get; init; }

    /// <summary>
    /// 命令耗时特征键 — 通知器据此查历史耗时，把"这类命令通常要多久"写进到期待决提示（ADR 0172）
    /// </summary>
    public string? CommandSignature { get; init; }

    /// <summary>
    /// 挂起时长 — 墙钟已过但进程未被调度的时间（睡眠/休眠/时钟跳变），不计入 <see cref="Elapsed"/>（ADR 0177）
    /// <para>大于阈值时提示语必须如实标注，否则主代理与用户会把"睡着的 3 小时"读成"跑了 3 小时"。</para>
    /// </summary>
    public TimeSpan Suspended { get; init; }
}

/// <summary>
/// 工具提示送达回执（ADR 0177）— 执行层据此判断"能不能替主代理处决"
/// </summary>
public enum ToolNoticeReceipt {
    /// <summary>已作为新一轮输入，或已进入运行中轮次的 step 邮箱 — 主代理会看到</summary>
    Delivered,

    /// <summary>只进了无人消费的邮箱 / 无唤醒目标 / 被拒绝 / 冷却丢弃 — 不能据此终止任务</summary>
    Undeliverable
}

/// <summary>
/// 工具超时通知器 — 工具到达 WarningThreshold 时唤醒宿主 AI 决策，到达 KillThreshold 时强制杀死（ADR 0153）
/// <para>
/// 由 ToolTimeoutNotifier 实现（Composition），注入 ISteerInputMailbox 轮内注入提示词 + 中断当前步。
/// SessionToolMap.StartMonitoring 调用此接口，替代旧的 Func 委托回调。
/// </para>
/// <para>ADR 0177：每个方法返回送达回执，未送达（<see cref="ToolNoticeReceipt.Undeliverable"/>）时执行层不得处决。</para>
/// </summary>
public interface IToolTimeoutNotifier {
    /// <summary>
    /// 工具到达 WarningThreshold 时唤醒宿主 AI — 注入 steer 提示 + 中断当前步（ADR 0153 唤醒策略）
    /// </summary>
    /// <param name="info">工具超时信息</param>
    /// <param name="ct">取消令牌</param>
    Task<ToolNoticeReceipt> NotifyWarningAsync(ToolTimeoutInfo info, CancellationToken ct = default);

    /// <summary>
    /// 工具到达 KillThreshold 时强制杀死 — 通知宿主 AI 已杀死（KillByAgent 已处理进程杀死，此方法为通知补充）
    /// </summary>
    /// <param name="info">工具超时信息</param>
    /// <param name="ct">取消令牌</param>
    Task<ToolNoticeReceipt> NotifyKillAsync(ToolTimeoutInfo info, CancellationToken ct = default);

    /// <summary>
    /// 即将越过硬上限的二次确认 — 兜底终止前的最后一次提醒，主代理可续期或停止（ADR 0172）
    /// </summary>
    /// <param name="info">工具超时信息</param>
    /// <param name="ct">取消令牌</param>
    Task<ToolNoticeReceipt> NotifyHardLimitAsync(ToolTimeoutInfo info, CancellationToken ct = default)
        => Task.FromResult(ToolNoticeReceipt.Undeliverable);
}
