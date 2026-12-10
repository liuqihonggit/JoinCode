namespace Core.Scheduling.Cron;

/// <summary>
/// Cron 调度器选项
/// </summary>
public sealed record CronSchedulerOptions {
    /// <summary>
    /// 任务触发时的回调
    /// </summary>
    public Func<CronTask, Task>? OnFire { get; init; }

    /// <summary>
    /// 检查间隔（毫秒），默认 1000
    /// </summary>
    public int CheckIntervalMs { get; init; } = WorkflowConstants.Scheduling.CronCheckIntervalMs;

    /// <summary>
    /// 任务存储目录路径
    /// </summary>
    public string? TasksDirectory { get; init; }

    /// <summary>
    /// 抖动配置
    /// </summary>
    public CronJitterConfig JitterConfig { get; init; } = CronJitterConfig.Default;

    /// <summary>
    /// 任务过滤器
    /// </summary>
    public Func<CronTask, bool>? Filter { get; init; }
}
