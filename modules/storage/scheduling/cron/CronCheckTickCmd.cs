namespace Core.Scheduling.Cron;

/// <summary>
/// 检查周期 tick 命令 — 由 Timer 触发自消息
/// </summary>
public sealed record CronCheckTickCmd : ICronSchedulerCommand;
