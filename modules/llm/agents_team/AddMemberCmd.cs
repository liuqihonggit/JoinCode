namespace Core.Agents.Coordinator;

/// <summary>添加团队成员 — 对应 AddTeamMemberAsync</summary>
public sealed record AddMemberCmd(
    TeamId TeamId,
    string AgentId,
    TaskCompletionSource<OperationResult<TeamInfo?>> Reply) : TeamCommand;
