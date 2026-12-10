namespace Core.Scheduling.Cron;

internal sealed record GetAllTasksCmd(CancellationToken Ct, TaskCompletionSource<IReadOnlyList<CronTask>> Tcs) : ICronStoreCommand;
