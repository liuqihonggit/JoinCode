namespace Core.Agents.Coordinator;

/// <summary>设置成员活跃状态 — 对应 SetMemberActiveAsync</summary>
public sealed record SetMemberActiveCmd(
    TeamId TeamId,
    AgentId AgentId,
    bool IsActive,
    TaskCompletionSource<OperationResult<TeamInfo?>> Reply) : TeamCommand;
