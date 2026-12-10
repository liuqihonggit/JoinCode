namespace Core.Goal;

/// <summary>
/// 重置心跳命令 — 携带完成信号
/// </summary>
/// <param name="Tcs">完成信号源</param>
public sealed record ResetHeartbeatCmd(TaskCompletionSource Tcs) : IGoalHeartbeatCommand;
