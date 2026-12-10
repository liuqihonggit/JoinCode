namespace JoinCode.Transport.Bridge;

/// <summary>定时刷新触发命令</summary>
public sealed record FlushTickCmd<T> : IFlushGateCommand<T>;
