namespace JoinCode.Transport.Bridge;

/// <summary>手动触发刷新命令</summary>
public sealed record FlushManualCmd<T>(TaskCompletionSource Tcs) : IFlushGateCommand<T>;
