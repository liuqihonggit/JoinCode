namespace Core.Memdir;

internal sealed record AddTeamMemoryPathCmd(string TeamId, string Path, bool IsShared, List<string>? AllowedAgents, CancellationToken Ct, TaskCompletionSource Tcs) : IMemoryMgmtCommand;
