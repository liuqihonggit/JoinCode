namespace Core.Query.UsdBudget;

/// <summary>
/// 检查预算是否超限命令
/// </summary>
/// <param name="Tcs">结果回源</param>
public sealed record IsBudgetExceededCmd(TaskCompletionSource<bool> Tcs) : IUsdBudgetCommand;
