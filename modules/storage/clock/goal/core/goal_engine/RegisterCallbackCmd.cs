namespace Core.Goal;

/// <summary>
/// 注册回调命令 — 携带心跳回调委托
/// </summary>
/// <param name="Callback">心跳回调委托</param>
public sealed record RegisterCallbackCmd(Func<CancellationToken, ValueTask> Callback) : IGoalHeartbeatCommand;
