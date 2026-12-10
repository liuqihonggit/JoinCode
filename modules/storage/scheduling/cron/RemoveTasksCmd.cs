namespace Core.Scheduling.Cron;

internal sealed record RemoveTasksCmd(HashSet<string> Ids, CancellationToken Ct, TaskCompletionSource Tcs) : ICronStoreCommand;
