namespace Core.Scheduling.Cron;

internal sealed record GetTasksByAgentIdCmd(AgentId AgentId, CancellationToken Ct, TaskCompletionSource<IReadOnlyList<CronTask>> Tcs) : ICronStoreCommand;
