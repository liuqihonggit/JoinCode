namespace Core.Scheduling.Tasks;

internal sealed record RegisterTeammateCmd(
    TeammateId TeammateId,
    TeammateState State,
    Channel<CoordinatorMessage> PendingChannel,
    TaskCompletionSource Tcs) : ITeammateCommand;
