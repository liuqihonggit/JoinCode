namespace Core.Scheduling.Tasks;

internal sealed record InterruptTeammateCmd(
    TeammateId TeammateId,
    TaskCompletionSource<bool> Tcs) : ITeammateCommand;
