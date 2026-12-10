namespace Core.Scheduling.Cron;

/// <summary>
/// 移除在飞任务标记命令 — 任务执行完成后释放占位
/// </summary>
public sealed record CronRemoveInFlightCmd(string TaskId) : ICronSchedulerCommand;
