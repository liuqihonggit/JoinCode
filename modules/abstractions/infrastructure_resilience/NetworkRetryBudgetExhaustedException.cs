namespace Infrastructure.Utils.Resilience;

/// <summary>
/// 24h 重试预算耗尽异常 — TotalBudget 驱动模式下，重试总时长超过预算时抛出
/// </summary>
public sealed class NetworkRetryBudgetExhaustedException(string message) : Exception(message);
