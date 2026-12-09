namespace Core.Scheduling.Tasks;

internal sealed record TryCleanupTeammateCmd(
    string TeammateId,
    TaskCompletionSource Tcs) : ITeammateCommand;
