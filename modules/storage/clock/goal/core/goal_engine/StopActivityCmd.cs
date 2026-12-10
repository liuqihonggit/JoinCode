namespace Core.Goal;

/// <summary>
/// 停止活动命令 — 携带活动原因与完成信号
/// </summary>
/// <param name="Reason">活动原因</param>
/// <param name="Tcs">完成信号源</param>
public sealed record StopActivityCmd(SessionActivityReason Reason, TaskCompletionSource Tcs) : IGoalHeartbeatCommand;
