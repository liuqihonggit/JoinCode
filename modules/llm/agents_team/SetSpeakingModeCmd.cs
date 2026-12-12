namespace Core.Agents.Coordinator;

/// <summary>设置发言模式 — 对应 SetSpeakingModeAsync</summary>
public sealed record SetSpeakingModeCmd(
    string TeamId,
    SpeakingMode Mode,
    string ModeratorId,
    TaskCompletionSource<OperationResult<TeamInfo?>> Reply) : TeamCommand;
