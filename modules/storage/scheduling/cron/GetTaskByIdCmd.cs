namespace Core.Scheduling.Cron;

internal sealed record GetTaskByIdCmd(string Id, CancellationToken Ct, TaskCompletionSource<CronTask?> Tcs) : ICronStoreCommand;
