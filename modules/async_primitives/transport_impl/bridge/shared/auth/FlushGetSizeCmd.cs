namespace JoinCode.Transport.Bridge;

/// <summary>获取当前批次大小命令</summary>
public sealed record FlushGetSizeCmd<T>(TaskCompletionSource<int> Tcs) : IFlushGateCommand<T>;
