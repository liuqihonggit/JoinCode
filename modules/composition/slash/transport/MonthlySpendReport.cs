namespace JoinCode.ChatCommands;

/// <summary>
/// 月度花费显示与阈值告警 — 供 /status 概览使用，受 MonthlySpend / MonthlySpendAlerts 开关族门控。
/// <para>阈值来自参数目录 MonthlySpendAlerts.FirstMark / SecondMark（默认 70 / 85）。</para>
/// </summary>
public static class MonthlySpendReport {
    private static readonly int FirstAlertMark = FeatureFlagCatalog.GetInt("MonthlySpendAlerts.FirstMark");
    private static readonly int SecondAlertMark = FeatureFlagCatalog.GetInt("MonthlySpendAlerts.SecondMark");

    /// <summary>
    /// 构建当月花费行 — 总开关关闭返回 null；月限额大于 0 时追加月限额与使用率。
    /// </summary>
    /// <param name="monthlySpent">当月已花费（USD）。</param>
    /// <param name="monthlyCeiling">月限额（USD）；不大于 0 时只显示花费金额。</param>
    /// <returns>概览行文本；总开关关闭时返回 null。</returns>
    public static string? BuildReadoutLine(decimal monthlySpent, decimal monthlyCeiling) {
        if (!JccFeatureFlags.MonthlySpendEnabled) return null;
        var spentText = CostCommand.FormatCost(monthlySpent);
        if (monthlyCeiling <= 0) return $"月度花费:   {spentText} USD";
        var used = monthlySpent * 100m / monthlyCeiling;
        return $"月度花费:   {spentText} / {CostCommand.FormatCost(monthlyCeiling)} USD（已用 {used:F1}%）";
    }

    /// <summary>
    /// 构建月度花费告警行 — 总开关或告警子开关关闭、未达首档阈值或无月限额时返回 null。
    /// </summary>
    /// <param name="monthlySpent">当月已花费（USD）。</param>
    /// <param name="monthlyCeiling">月限额（USD）；不大于 0 时不告警。</param>
    /// <returns>告警文本；无需告警时返回 null。</returns>
    public static string? BuildWarning(decimal monthlySpent, decimal monthlyCeiling) {
        if (!JccFeatureFlags.MonthlySpendEnabled || !JccFeatureFlags.MonthlySpendAlertsEnabled) return null;
        if (monthlyCeiling <= 0 || monthlySpent <= 0) return null;
        var used = monthlySpent * 100m / monthlyCeiling;
        if (used < FirstAlertMark) return null;
        var money = $"{CostCommand.FormatCost(monthlySpent)} / {CostCommand.FormatCost(monthlyCeiling)}";
        if (monthlySpent >= monthlyCeiling) return $"本月已使用 {used:F1}%（{money}），已超月度限额";
        var mark = used >= SecondAlertMark ? SecondAlertMark : FirstAlertMark;
        return $"本月已使用 {used:F1}%（{money}），已达 {mark}% 告警线";
    }
}
