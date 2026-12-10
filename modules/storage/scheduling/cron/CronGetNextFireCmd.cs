namespace Core.Scheduling.Cron;

/// <summary>
/// 查询下次触发时间命令 — 通过 TaskCompletionSource 返回结果
/// </summary>
public sealed record CronGetNextFireCmd(TaskCompletionSource<long?> Tcs) : ICronSchedulerCommand;
