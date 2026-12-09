namespace Core.Scheduling.Tasks;

internal sealed record SetWorkCtsCmd(
    string TeammateId,
    CancellationTokenSource WorkCts,
    TaskCompletionSource Tcs) : ITeammateCommand;
