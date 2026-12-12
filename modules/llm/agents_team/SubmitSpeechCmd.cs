namespace Core.Agents.Coordinator;

/// <summary>提交发言选择 — 对应 SubmitSpeechAsync</summary>
public sealed record SubmitSpeechCmd(
    string TeamId,
    string SpeakerId,
    SpeechChoice Choice,
    string? Content,
    TaskCompletionSource<OperationResult<RoundTurn?>> Reply) : TeamCommand;
