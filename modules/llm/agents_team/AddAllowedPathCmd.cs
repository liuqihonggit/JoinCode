namespace Core.Agents.Coordinator;

/// <summary>添加允许路径 — 对应 AddTeamAllowedPathAsync</summary>
public sealed record AddAllowedPathCmd(
    string TeamId,
    string Path,
    AccessLevel AccessLevel,
    TaskCompletionSource<OperationResult<TeamInfo?>> Reply) : TeamCommand;
