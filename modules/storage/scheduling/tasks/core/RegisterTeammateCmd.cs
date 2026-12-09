namespace Core.Scheduling.Tasks;

internal sealed record RegisterTeammateCmd(
    string TeammateId,
    TeammateState State,
    Channel<CoordinatorMessage> PendingChannel,
    TaskCompletionSource Tcs) : ITeammateCommand;
