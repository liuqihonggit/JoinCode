namespace Core.Agents.Coordinator;

/// <summary>提交会议额度账本变更 — 对应 UpdateBudgetAsync — DSG061 / ADR 0204。</summary>
public sealed record UpdateBudgetCmd(
    string TeamId,
    MeetingBudget Budget,
    IReadOnlyList<string>? OfflineMemberIds,
    TaskCompletionSource<OperationResult<MeetingBudget?>> Reply) : TeamCommand;
