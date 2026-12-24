namespace Core.Agents.Coordinator;

/// <summary>设置发言模式 — 对应 SetSpeakingModeAsync</summary>
public sealed record SetSpeakingModeCmd(
    TeamId TeamId,
    SpeakingMode Mode,
    AgentId ModeratorId,
    TaskCompletionSource<OperationResult<TeamInfo?>> Reply) : TeamCommand;
