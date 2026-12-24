namespace Core.Memdir;

internal sealed record RemoveTeamMemoryPathCmd(TeamId TeamId, string Path, CancellationToken Ct, TaskCompletionSource<bool> Tcs) : IMemoryMgmtCommand;
