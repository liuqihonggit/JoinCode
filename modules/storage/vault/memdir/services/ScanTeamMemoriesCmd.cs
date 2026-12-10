namespace Core.Memdir;

internal sealed record ScanTeamMemoriesCmd(string TeamId, string Query, int Limit, CancellationToken Ct, TaskCompletionSource<MemoryScanResult> Tcs) : IMemoryMgmtCommand;
