namespace Core.Query.UsdBudget;

/// <summary>
/// 获取预算状态命令
/// </summary>
/// <param name="Tcs">结果回源</param>
public sealed record GetBudgetStatusCmd(TaskCompletionSource<UsdBudgetStatus> Tcs) : IUsdBudgetCommand;
