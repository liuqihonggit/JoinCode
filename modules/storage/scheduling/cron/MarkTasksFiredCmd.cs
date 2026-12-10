namespace Core.Scheduling.Cron;

internal sealed record MarkTasksFiredCmd(HashSet<string> Ids, long FiredAt, CancellationToken Ct, TaskCompletionSource Tcs) : ICronStoreCommand;
