namespace Core.Agents.Coordinator;

/// <summary>设置成员模型画像 — 对应 SetMemberModelAsync — DSG061 / ADR 0204。</summary>
public sealed record SetMemberModelCmd(
    string TeamId,
    string AgentId,
    ModelRef? Model,
    TaskCompletionSource<OperationResult<TeamInfo?>> Reply) : TeamCommand;
