namespace Core.Query.UsdBudget;

/// <summary>
/// USD 预算管理器接口 — 通过 Actor 模型实现线程安全的预算查询与记录
/// </summary>
public interface IUsdBudgetManager {
    /// <summary>
    /// 检查 USD 预算是否已超限
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>已超限返回 true，否则返回 false</returns>
    Task<bool> IsBudgetExceededAsync(CancellationToken ct = default);

    /// <summary>
    /// 获取当前 USD 预算状态快照
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>预算状态</returns>
    Task<UsdBudgetStatus> GetBudgetStatusAsync(CancellationToken ct = default);

    /// <summary>
    /// 记录一笔 USD 成本消耗
    /// </summary>
    /// <param name="costUsd">成本金额（美元）</param>
    /// <param name="reason">消耗原因</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步操作的任务</returns>
    Task RecordCostAsync(decimal costUsd, string reason, CancellationToken ct = default);

    /// <summary>
    /// 预算告警事件 — 使用率达到阈值时触发
    /// </summary>
    event EventHandler<UsdBudgetAlertEventArgs>? BudgetAlert;
}
