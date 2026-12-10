namespace Core.Memdir;

internal sealed record GetTeamMemoryPathsCmd(string? TeamId, CancellationToken Ct, TaskCompletionSource<List<TeamMemoryPath>> Tcs) : IMemoryMgmtCommand;
