namespace Core.Configuration;

/// <summary>查询是否处于冷却期</summary>
public sealed record IsInCooldownQuery(TaskCompletionSource<bool> Reply) : FastModeCommand;
