namespace Core.Scheduling.Tasks;

internal sealed record StopTeammateCmd(
    TeammateId TeammateId,
    TaskCompletionSource Tcs) : ITeammateCommand;
