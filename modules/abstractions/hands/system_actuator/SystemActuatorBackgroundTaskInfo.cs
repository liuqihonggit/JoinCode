namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 系统执行器后台任务信息
/// </summary>
public sealed record SystemActuatorBackgroundTaskInfo {
    /// <summary>获取后台任务 ID。</summary>
    public required TaskId TaskId { get; init; }
    /// <summary>获取命令字符串。</summary>
    public required string Command { get; init; }
    /// <summary>获取任务执行状态。</summary>
    public required TaskExecutionStatus Status { get; init; }
    /// <summary>获取任务创建时间。</summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    /// <summary>获取任务启动时间。</summary>
    public DateTime? StartedAt { get; init; }
    /// <summary>获取任务完成时间。</summary>
    public DateTime? CompletedAt { get; init; }
    /// <summary>获取标准输出内容。</summary>
    public string? Stdout { get; init; }
    /// <summary>获取标准错误内容。</summary>
    public string? Stderr { get; init; }
    /// <summary>获取进程退出码。</summary>
    public int? ExitCode { get; init; }
    /// <summary>获取错误信息。</summary>
    public string? ErrorMessage { get; init; }
    /// <summary>获取工作目录。</summary>
    public string? WorkingDirectory { get; init; }
    /// <summary>获取代理 ID。</summary>
    public AgentId? AgentId { get; init; }
    /// <summary>
    /// 活跃运行时长（ADR 0177 — 不含睡眠/挂起；零值表示该任务没有接入活跃时钟）
    /// <para>面板显示"跑了多久"必须用这个值：睡眠 3 小时之后的墙钟差会把 10 分钟的任务说成 3 小时，
    /// 而用户看到"3 小时"只会以为它快被超时杀掉了。</para>
    /// </summary>
    public TimeSpan ActiveElapsed { get; init; }
    /// <summary>其中睡眠/挂起时长（ADR 0177 — 仅展示用；零值表示未检测到睡眠）</summary>
    public TimeSpan Suspended { get; init; }
}
