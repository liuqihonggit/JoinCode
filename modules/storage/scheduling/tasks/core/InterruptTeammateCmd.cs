namespace Core.Scheduling.Tasks;

internal sealed record InterruptTeammateCmd(
    string TeammateId,
    TaskCompletionSource<bool> Tcs) : ITeammateCommand;
