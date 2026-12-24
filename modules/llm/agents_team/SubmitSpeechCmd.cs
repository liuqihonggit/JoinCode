namespace Core.Agents.Coordinator;

/// <summary>提交发言选择 — 对应 SubmitSpeechAsync</summary>
public sealed record SubmitSpeechCmd(
    TeamId TeamId,
    AgentId SpeakerId,
    SpeechChoice Choice,
    string? Content,
    TaskCompletionSource<OperationResult<RoundTurn?>> Reply) : TeamCommand;
