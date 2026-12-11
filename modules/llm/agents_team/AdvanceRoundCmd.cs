namespace Core.Agents.Coordinator;

/// <summary>推进一轮轮盘 — 对应 AdvanceRoundAsync</summary>
public sealed record AdvanceRoundCmd(
    string TeamId,
    int WaterlineThreshold,
    TaskCompletionSource<OperationResult<RoundTurn?>> Reply) : TeamCommand;
