namespace Core.Query.UsdBudget;

/// <summary>
/// 记录成本命令
/// </summary>
/// <param name="CostUsd">成本金额（美元）</param>
/// <param name="Reason">消耗原因</param>
/// <param name="Tcs">结果回源</param>
public sealed record RecordCostCmd(decimal CostUsd, string Reason, TaskCompletionSource Tcs) : IUsdBudgetCommand;
