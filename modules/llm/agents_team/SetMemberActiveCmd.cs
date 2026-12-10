namespace Core.Agents.Coordinator;

/// <summary>设置成员活跃状态 — 对应 SetMemberActiveAsync</summary>
public sealed record SetMemberActiveCmd(
    string TeamId,
    string AgentId,
    bool IsActive,
    TaskCompletionSource<OperationResult<TeamInfo?>> Reply) : TeamCommand;
