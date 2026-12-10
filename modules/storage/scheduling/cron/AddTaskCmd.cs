namespace Core.Scheduling.Cron;

internal sealed record AddTaskCmd(CreateCronTaskRequest Request, CancellationToken Ct, TaskCompletionSource<CronTask> Tcs) : ICronStoreCommand;
