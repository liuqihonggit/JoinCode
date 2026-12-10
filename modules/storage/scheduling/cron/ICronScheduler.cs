namespace Core.Scheduling.Cron;

/// <summary>
/// Cron 调度器接口
/// </summary>
public interface ICronScheduler {
    /// <summary>
    /// 启动调度器
    /// </summary>
    Task StartAsync(CancellationToken ct = default);

    /// <summary>
    /// 停止调度器
    /// </summary>
    Task StopAsync(CancellationToken ct = default);

    /// <summary>
    /// 获取下一个触发时间（Unix 时间戳毫秒），如果没有任务则返回 null
    /// </summary>
    Task<long?> GetNextFireTimeAsync(CancellationToken ct = default);
}
