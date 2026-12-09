namespace Core.Scheduling.Tasks;

internal sealed record StopTeammateCmd(
    string TeammateId,
    TaskCompletionSource Tcs) : ITeammateCommand;
