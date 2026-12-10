namespace Core.Scheduling.Cron;

/// <summary>
/// 通知任务变更命令 — 清除下次触发时间缓存
/// </summary>
public sealed record CronNotifyChangedCmd : ICronSchedulerCommand;
