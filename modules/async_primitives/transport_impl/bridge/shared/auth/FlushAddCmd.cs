namespace JoinCode.Transport.Bridge;

/// <summary>添加条目到批次命令</summary>
public sealed record FlushAddCmd<T>(T Item, TaskCompletionSource Tcs) : IFlushGateCommand<T>;
