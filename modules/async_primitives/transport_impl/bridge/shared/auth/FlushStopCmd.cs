namespace JoinCode.Transport.Bridge;

/// <summary>停止定时刷新循环命令</summary>
public sealed record FlushStopCmd<T>(TaskCompletionSource Tcs) : IFlushGateCommand<T>;
