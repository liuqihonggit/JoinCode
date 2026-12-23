namespace Core.Memdir;

internal sealed record ScanTeamMemoriesCmd(TeamId TeamId, string Query, int Limit, CancellationToken Ct, TaskCompletionSource<MemoryScanResult> Tcs) : IMemoryMgmtCommand;
