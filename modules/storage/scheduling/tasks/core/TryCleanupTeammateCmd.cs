namespace Core.Scheduling.Tasks;

internal sealed record TryCleanupTeammateCmd(
    TeammateId TeammateId,
    TaskCompletionSource Tcs) : ITeammateCommand;
