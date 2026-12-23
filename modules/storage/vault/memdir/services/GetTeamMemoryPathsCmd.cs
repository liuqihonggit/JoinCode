namespace Core.Memdir;

internal sealed record GetTeamMemoryPathsCmd(TeamId? TeamId, CancellationToken Ct, TaskCompletionSource<List<TeamMemoryPath>> Tcs) : IMemoryMgmtCommand;
