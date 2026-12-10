namespace Core.Scheduling.Cron;

internal sealed record GetTasksByAgentIdCmd(string AgentId, CancellationToken Ct, TaskCompletionSource<IReadOnlyList<CronTask>> Tcs) : ICronStoreCommand;
