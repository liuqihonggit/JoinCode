namespace Core.Configuration;

/// <summary>查询是否激活</summary>
public sealed record GetIsActiveQuery(TaskCompletionSource<bool> Reply) : FastModeCommand;
