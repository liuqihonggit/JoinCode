namespace Core.Memdir;

internal sealed record GetMemoryAgeInfoCmd(CancellationToken Ct, TaskCompletionSource<List<MemoryAgeInfo>> Tcs) : IMemoryMgmtCommand;
