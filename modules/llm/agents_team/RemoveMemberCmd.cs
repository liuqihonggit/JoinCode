namespace Core.Agents.Coordinator;

/// <summary>移除团队成员 — 对应 RemoveTeamMemberAsync</summary>
public sealed record RemoveMemberCmd(
    string TeamId,
    string AgentId,
    TaskCompletionSource<OperationResult<TeamInfo?>> Reply) : TeamCommand;
