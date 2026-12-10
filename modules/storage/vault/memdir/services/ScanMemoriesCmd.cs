namespace Core.Memdir;

internal sealed record ScanMemoriesCmd(string Query, string? Category, int Limit, CancellationToken Ct, TaskCompletionSource<MemoryScanResult> Tcs) : IMemoryMgmtCommand;
