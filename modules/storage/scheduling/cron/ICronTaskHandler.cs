namespace Core.Scheduling.Cron;

/// <summary>
/// Cron 任务触发处理器接口
/// </summary>
public interface ICronTaskHandler {
    /// <summary>
    /// 处理触发的 Cron 任务
    /// </summary>
    Task OnFireAsync(CronTask task);
}
