namespace Core.Goal;

/// <summary>
/// 心跳滴答命令 — 定时器触发时发送
/// </summary>
public sealed record HeartbeatTickCmd : IGoalHeartbeatCommand;
