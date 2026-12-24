namespace Core.Scheduling.Tasks;

internal sealed record SetWorkCtsCmd(
    TeammateId TeammateId,
    CancellationTokenSource WorkCts,
    TaskCompletionSource Tcs) : ITeammateCommand;
