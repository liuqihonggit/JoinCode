namespace Core.Query.UsdBudget;

/// <summary>
/// USD 预算告警事件参数
/// </summary>
public sealed partial class UsdBudgetAlertEventArgs : EventArgs {
    /// <summary>
    /// 使用率（0.0-1.0）
    /// </summary>
    public required double UsagePercentage { get; init; }

    /// <summary>
    /// 已使用金额
    /// </summary>
    public required decimal TotalUsed { get; init; }

    /// <summary>
    /// 预算上限
    /// </summary>
    public required decimal MaxBudget { get; init; }

    /// <summary>
    /// 告警消息
    /// </summary>
    public required string Message { get; init; }
}
