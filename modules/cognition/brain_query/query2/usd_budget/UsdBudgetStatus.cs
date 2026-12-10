namespace Core.Query.UsdBudget;

/// <summary>
/// USD 预算状态快照
/// </summary>
public sealed partial class UsdBudgetStatus {
    /// <summary>
    /// 预算上限
    /// </summary>
    public required decimal MaxBudget { get; init; }

    /// <summary>
    /// 已使用金额
    /// </summary>
    public required decimal TotalUsed { get; init; }

    /// <summary>
    /// 剩余金额
    /// </summary>
    public required decimal Remaining { get; init; }

    /// <summary>
    /// 使用率（0.0-1.0）
    /// </summary>
    public required double UsagePercentage { get; init; }

    /// <summary>
    /// 是否已超限
    /// </summary>
    public required bool IsExceeded { get; init; }
}
