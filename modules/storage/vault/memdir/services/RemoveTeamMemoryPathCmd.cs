namespace Core.Memdir;

internal sealed record RemoveTeamMemoryPathCmd(string TeamId, string Path, CancellationToken Ct, TaskCompletionSource<bool> Tcs) : IMemoryMgmtCommand;
