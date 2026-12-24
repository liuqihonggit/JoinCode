namespace JoinCode.Abstractions.Models.Agent;

/// <summary>
/// 成员掉线原因 — 编排层判定结果，驱动轮盘跳过（DSG061 / ADR 0204）。
/// <para>Active=在线；QuotaExhausted=额度耗尽；TooManyErrors=连续错误超限；Manual=主持人手动停权。</para>
/// </summary>
public enum PresenceStatus {
    /// <summary>在线，可获得发言机会。</summary>
    Active = 0,
    /// <summary>成员级或会议级额度不足。</summary>
    QuotaExhausted = 1,
    /// <summary>连续错误次数超过阈值。</summary>
    TooManyErrors = 2,
    /// <summary>主持人手动停权。</summary>
    Manual = 3,
}

/// <summary>
/// 掉线判定输出 — 是否掉线 + 原因状态 + 面向开会提示的说明（JCC10011：公开签名禁元组）。
/// </summary>
public sealed record PresenceVerdict {
    /// <summary>是否应转为掉线。</summary>
    public bool ShouldGoOffline { get; init; }
    /// <summary>掉线原因状态；在线时为 Active。</summary>
    public PresenceStatus Status { get; init; }
    /// <summary>面向提示/日志的原因说明；在线时为空串。</summary>
    public string Reason { get; init; } = string.Empty;
}

/// <summary>
/// 成员在场策略零件（DSG061 / ADR 0204）— 纯静态逻辑，零 IO，可确定性单测。
/// <para>规则：预算准入被拒（任一层额度不足）→ QuotaExhausted；连续错误达阈值 → TooManyErrors；否则在线。</para>
/// <para>本零件只产出判定，不改状态；调用方把判定落到 IsActive + 掉线原因，轮盘自然跳过离线成员。</para>
/// </summary>
public static class PresencePolicy {
    /// <summary>连续错误默认阈值。</summary>
    public static readonly int DefaultErrorThreshold = FeatureFlagCatalog.GetInt("PresencePolicy.DefaultErrorThreshold"); // yaml默认 3

    /// <summary>
    /// 依据预算准入结果与连续错误数判定成员是否掉线。
    /// </summary>
    /// <param name="decision">预算准入判定（Allowed=false 表示额度不足）。</param>
    /// <param name="consecutiveErrors">连续错误次数。</param>
    /// <param name="errorThreshold">连续错误阈值，非正数时取默认值。</param>
    /// <returns>掉线判定。</returns>
    public static PresenceVerdict Decide(
        BudgetDecision decision,
        int consecutiveErrors,
        int? errorThreshold = null) {
        if (!decision.Allowed) {
            return new PresenceVerdict {
                ShouldGoOffline = true,
                Status = PresenceStatus.QuotaExhausted,
                Reason = string.IsNullOrWhiteSpace(decision.Reason)
                    ? $"额度不足（{decision.Shortfall}），成员暂停发言"
                    : decision.Reason,
            };
        }

        var threshold = errorThreshold is > 0 ? errorThreshold.Value : DefaultErrorThreshold;
        if (consecutiveErrors >= threshold) {
            return new PresenceVerdict {
                ShouldGoOffline = true,
                Status = PresenceStatus.TooManyErrors,
                Reason = $"连续 {consecutiveErrors} 次错误（阈值 {threshold}），成员暂停发言。请排查该成员的模型端点与密钥后恢复。",
            };
        }

        return new PresenceVerdict { ShouldGoOffline = false, Status = PresenceStatus.Active };
    }
}

/// <summary>开会提示中的单个成员状态快照。</summary>
public sealed record BriefMember {
    /// <summary>成员 AgentId。</summary>
    public required AgentId AgentId { get; init; }
    /// <summary>成员角色（可空）。</summary>
    public string? Role { get; init; }
    /// <summary>成员级额度上限（USD）；null 表示只用会议总池。</summary>
    public decimal? QuotaUsd { get; init; }
    /// <summary>是否在线。</summary>
    public bool IsActive { get; init; }
    /// <summary>掉线原因状态；在线时为 Active。</summary>
    public PresenceStatus Status { get; init; } = PresenceStatus.Active;
    /// <summary>掉线原因文本（可空，用于让用户知道「怎么才能恢复」）。</summary>
    public string? OfflineReason { get; init; }
}

/// <summary>开会提示产出 — 供工具层投影为提示词文本（JCC10011：公开签名禁元组）。</summary>
public sealed record MeetingBriefInfo {
    /// <summary>会议总池余额（USD，含预占扣减）。</summary>
    public decimal RemainingUsd { get; init; }
    /// <summary>会议总池上限（USD）。</summary>
    public decimal TotalUsd { get; init; }
    /// <summary>在线成员数。</summary>
    public int ActiveCount { get; init; }
    /// <summary>离线成员数。</summary>
    public int OfflineCount { get; init; }
    /// <summary>逐行提示文本（总池 + 各成员额度/在线状态）。</summary>
    public IReadOnlyList<string> Lines { get; init; } = Array.Empty<string>();
}

/// <summary>
/// 开会提示零件（DSG061 / ADR 0204）— 纯静态逻辑，把预算与成员状态投影为开会上下文。
/// </summary>
public static class MeetingBrief {
    /// <summary>
    /// 构建开会提示：总池余额 + 每位成员的模型额度与在线状态。
    /// </summary>
    /// <param name="budget">会议额度账本。</param>
    /// <param name="members">成员状态快照。</param>
    /// <returns>开会提示产出。</returns>
    public static MeetingBriefInfo Build(MeetingBudget budget, IReadOnlyList<BriefMember> members) {
        var lines = new List<string>(members.Count + 2) {
            $"会议预算：总池 {MeetingBudget.FormatUsd(budget.TotalUsd)} USD，剩余 {MeetingBudget.FormatUsd(budget.RemainingUsd)} USD" +
            (budget.ReservedTotal > 0m ? $"（含在途预占 {MeetingBudget.FormatUsd(budget.ReservedTotal)}）" : string.Empty),
        };

        var active = 0;
        var offline = 0;        foreach (var member in members) {
            var spent = MeetingBudget.FormatUsd(budget.SpentOf(member.AgentId.Value));
            if (member.IsActive) {
                active++;
                var quota = member.QuotaUsd is { } q ? $"{MeetingBudget.FormatUsd(q)} USD" : "未单设（用总池）";
                var remaining = member.QuotaUsd is { } cap
                    ? $"，剩余 {MeetingBudget.FormatUsd(Math.Max(0m, cap - budget.SpentOf(member.AgentId.Value)))} USD"
                    : string.Empty;
                lines.Add($"· {member.AgentId}{(member.Role is null ? string.Empty : $"（{member.Role}）")}：在线，成员额度 {quota}，已花 {spent} USD{remaining}");
            } else {
                offline++;
                var reason = string.IsNullOrWhiteSpace(member.OfflineReason)
                    ? string.Empty
                    : $"：{Truncate(member.OfflineReason, 90)}";
                lines.Add($"· {member.AgentId}：离线（{FormatStatus(member.Status)}）{reason}，已花 {spent} USD");
            }
        }

        lines.Add($"成员：在线 {active} / 共 {members.Count}" +
                  (offline > 0 ? $"（离线 {offline}，轮盘自动跳过；充值或修好端点后用 team_rejoin_member 复会）" : string.Empty));

        return new MeetingBriefInfo {
            RemainingUsd = budget.RemainingUsd,
            TotalUsd = budget.TotalUsd,
            ActiveCount = active,
            OfflineCount = offline,
            Lines = lines,
        };
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : string.Concat(text.AsSpan(0, max), "…");

    private static string FormatStatus(PresenceStatus status) => status switch {
        PresenceStatus.QuotaExhausted => "额度耗尽",
        PresenceStatus.TooManyErrors => "连续错误",
        PresenceStatus.Manual => "手动停权",
        _ => "未知原因",
    };
}
