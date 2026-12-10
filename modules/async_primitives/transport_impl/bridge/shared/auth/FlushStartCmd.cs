namespace JoinCode.Transport.Bridge;

/// <summary>启动定时刷新循环命令</summary>
public sealed record FlushStartCmd<T>(TaskCompletionSource Tcs) : IFlushGateCommand<T>;
