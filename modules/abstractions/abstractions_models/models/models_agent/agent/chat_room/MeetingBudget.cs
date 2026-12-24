namespace JoinCode.Abstractions.Models.Agent;

/// <summary>
/// 额度不足层级 — 双层账本指出是哪一层拦住了发言（DSG061 / ADR 0204）。
/// <para>Member=成员级额度不足（该成员掉线，会议可继续）；Meeting=会议总池耗尽（会议结束）。</para>
/// </summary>
public enum BudgetShortfall {
    /// <summary>额度充足，允许发言。</summary>
    None = 0,

    /// <summary>成员级额度不足。</summary>
    Member = 1,

    /// <summary>会议总池额度不足。</summary>
    Meeting = 2,
}

/// <summary>
/// 会议双层额度账本 — 挂进 ChatRoomState，随房间持久化。
/// <para>双层：成员级额度（ModelRef.QuotaUsd，可选）+ 会议总池（TotalUsd，默认 200 USD）。</para>
/// <para>预占 + 冲正：发言前 Reserve 锁定估值，发言后 Settle 按实际 token 记账并释放预占；</para>
/// <para>准入是硬门槛，已在飞的发言按实际结算（可能小幅超出，下一轮准入会被拦）。</para>
/// </summary>
public sealed record MeetingBudget {
    /// <summary>会议总池默认上限（USD）。</summary>
    public static readonly decimal DefaultTotalUsd = FeatureFlagCatalog.GetDecimal("MeetingBudget.DefaultTotalUsd"); // yaml默认 200m

    /// <summary>会议总池上限（USD）。</summary>
    public decimal TotalUsd { get; init; } = DefaultTotalUsd;

    /// <summary>已按实际 token 结算的会议累计花费（USD）。</summary>
    public decimal SpentUsd { get; init; }

    /// <summary>在途发言的预占（memberId → 估值 USD）；一轮只点一人，故每成员最多一笔。</summary>
    public ImmutableDictionary<AgentId, decimal> Reserved { get; init; } = ImmutableDictionary<AgentId, decimal>.Empty;

    /// <summary>成员已结算花费（memberId → USD）。</summary>
    public ImmutableDictionary<AgentId, decimal> MemberSpent { get; init; } = ImmutableDictionary<AgentId, decimal>.Empty;

    /// <summary>成员在场状态（memberId → 掉线记录）；缺席表示在场 — DSG061 / ADR 0204。</summary>
    public ImmutableDictionary<AgentId, MemberOfflineRecord> Offline { get; init; } = ImmutableDictionary<AgentId, MemberOfflineRecord>.Empty;

    /// <summary>
    /// 成员连续错误次数（memberId → 次数）— 真实发言链路用于累计失败，
    /// 达 <see cref="PresencePolicy.DefaultErrorThreshold"/> 即掉线；成功发言后清零。
    /// </summary>
    public ImmutableDictionary<AgentId, int> MemberErrors { get; init; } = ImmutableDictionary<AgentId, int>.Empty;

    /// <summary>当前预占总额（USD）。</summary>
    public decimal ReservedTotal => Reserved.Values.Sum();

    /// <summary>会议总池剩余可用（USD）= 上限 - 已结算 - 在途预占。</summary>
    public decimal RemainingUsd => TotalUsd - SpentUsd - ReservedTotal;

    /// <summary>取成员已结算花费；未记录按 0。</summary>
    public decimal SpentOf(AgentId memberId) => MemberSpent.TryGetValue(memberId, out var value) ? value : 0m;

    /// <summary>取成员在途预占；未记录按 0。</summary>
    public decimal ReservedOf(AgentId memberId) => Reserved.TryGetValue(memberId, out var value) ? value : 0m;

    /// <summary>取成员连续错误次数；未记录按 0。</summary>
    public int ErrorsOf(AgentId memberId) => MemberErrors.TryGetValue(memberId, out var value) ? value : 0;

    /// <summary>取成员掉线记录；在线返回 null。</summary>
    public MemberOfflineRecord? OfflineOf(AgentId memberId) => Offline.TryGetValue(memberId, out var value) ? value : null;

    /// <summary>
    /// 金额显示：最多 4 位小数、至少 2 位，去掉无意义的尾零。
    /// <para>两次真机反馈逼出这个规则：<c>0.0023</c> 在两位小数下显示成 <c>0.00</c>（像没扣钱），
    /// 而 <c>5 - 0.0023 = 4.9977</c> 又显示成 <c>5.00</c>（像没花钱）。固定 4 位会让 <c>150.0000</c> 太丑，
    /// 所以按「有效位」自适应：4.9977 保留 4 位，5.00 仍是 5.00。</para>
    /// </summary>
    /// <param name="value">金额（USD）。</param>
    /// <returns>便于阅读的金额文本（不含单位）。</returns>
    public static string FormatUsd(decimal value) {
        if (value == 0m) return "0.00";

        var text = value.ToString("F4", CultureInfo.InvariantCulture);
        var trimmed = text.TrimEnd('0');
        var dotIndex = trimmed.IndexOf('.', StringComparison.Ordinal);
        if (dotIndex < 0) return text;

        var decimals = trimmed.Length - dotIndex - 1;
        return decimals >= 2 ? trimmed : trimmed.PadRight(dotIndex + 3, '0');
    }
}

/// <summary>成员掉线记录 — 状态 + 原因 + 发生时间，随账本持久化（DSG061 / ADR 0204）。</summary>
public sealed record MemberOfflineRecord {
    /// <summary>掉线原因状态。</summary>
    public required PresenceStatus Status { get; init; }
    /// <summary>面向提示/日志的原因说明。</summary>
    public required string Reason { get; init; }
    /// <summary>掉线发生时间（UTC）。</summary>
    public DateTime AtUtc { get; init; }
}

/// <summary>
/// 发言准入判定 — BudgetLedger.Check 的输出，含两层剩余额度与失败原因（供 presence-policy 消费）。
/// </summary>
public sealed record BudgetDecision {
    /// <summary>是否允许发言。</summary>
    public bool Allowed { get; init; }

    /// <summary>被拒层级；允许时为 None。</summary>
    public BudgetShortfall Shortfall { get; init; }

    /// <summary>本次预估成本（USD）。</summary>
    public decimal EstimatedCostUsd { get; init; }

    /// <summary>会议总池剩余可用（USD）。</summary>
    public decimal MeetingRemainingUsd { get; init; }

    /// <summary>成员级剩余可用（USD）；null 表示未设成员额度，只用会议池。</summary>
    public decimal? MemberRemainingUsd { get; init; }

    /// <summary>失败原因（带错误诱导四要素：为什么/什么触发/在哪修/怎么修）；允许时为空串。</summary>
    public string Reason { get; init; } = string.Empty;
}

/// <summary>
/// 会议额度账本零件（DSG061 / ADR 0204）— 纯静态逻辑，零 IO、零外部依赖，可确定性单测。
/// <para>预估单位沿用 ModelPricingTable 的每 1K token 单价（PromptCostPer1K / CompletionCostPer1K）。</para>
/// <para>扣减顺序：先校验成员级、再校验会议总池；两层都充足才放行（ADR 0204 决策3）。</para>
/// </summary>
public static class BudgetLedger {
    private const decimal TokensPerK = 1000m;

    /// <summary>
    /// 按 token 数与每 1K 单价估算成本（USD）。负数 token 与负单价按 0 处理（防御脏配置，不改变正常路径）。
    /// </summary>
    /// <param name="promptTokens">输入 token 数。</param>
    /// <param name="completionTokens">输出 token 数（发言前用乐观估值）。</param>
    /// <param name="promptCostPer1K">输入每 1K token 单价（USD）。</param>
    /// <param name="completionCostPer1K">输出每 1K token 单价（USD）。</param>
    /// <returns>预估成本（USD）。</returns>
    public static decimal EstimateCostUsd(
        int promptTokens,
        int completionTokens,
        decimal promptCostPer1K,
        decimal completionCostPer1K) {
        var prompt = promptCostPer1K < 0m ? 0m : promptCostPer1K;
        var completion = completionCostPer1K < 0m ? 0m : completionCostPer1K;
        var inputCost = promptTokens > 0 ? promptTokens / TokensPerK * prompt : 0m;
        var outputCost = completionTokens > 0 ? completionTokens / TokensPerK * completion : 0m;
        return inputCost + outputCost;
    }

    /// <summary>
    /// 准入校验：先成员级额度、再会议总池；任一不足即拒。
    /// </summary>
    /// <param name="budget">当前账本（不可变）。</param>
    /// <param name="memberId">发言成员 ID。</param>
    /// <param name="memberQuotaUsd">成员级额度上限；null 表示不设成员额度，只用会议池。</param>
    /// <param name="estimatedCostUsd">本次预估成本（USD）。</param>
    /// <returns>准入判定，含失败层级与原因。</returns>
    public static BudgetDecision Check(
        MeetingBudget budget,
        AgentId memberId,
        decimal? memberQuotaUsd,
        decimal estimatedCostUsd) {
        var meetingRemaining = budget.RemainingUsd;
        var memberRemaining = memberQuotaUsd is { } quota
            ? quota - budget.SpentOf(memberId) - budget.ReservedOf(memberId)
            : (decimal?)null;

        if (memberRemaining is { } available && estimatedCostUsd > available) {
            return new BudgetDecision {
                Shortfall = BudgetShortfall.Member,
                EstimatedCostUsd = estimatedCostUsd,
                MeetingRemainingUsd = meetingRemaining,
                MemberRemainingUsd = memberRemaining,
                Reason = $"成员 {memberId} 的额度不足：本次需 {estimatedCostUsd:F4} USD，可用 {available:F4} USD。" +
                         $"处置: /room rejoin {memberId} 2（充值并回座），或 /room topup 5 {memberId}（只加钱，再 /room rejoin {memberId}）。",
            };
        }

        if (estimatedCostUsd > meetingRemaining) {
            return new BudgetDecision {
                Shortfall = BudgetShortfall.Meeting,
                EstimatedCostUsd = estimatedCostUsd,
                MeetingRemainingUsd = meetingRemaining,
                MemberRemainingUsd = memberRemaining,
                Reason = $"会议总池额度不足：本次需 {estimatedCostUsd:F4} USD，剩余 {meetingRemaining:F4} USD。" +
                         "处置: /room topup 5 给会议总池充值，再 /room rejoin <成员> 让冻结成员回座。",
            };
        }

        return new BudgetDecision {
            Allowed = true,
            Shortfall = BudgetShortfall.None,
            EstimatedCostUsd = estimatedCostUsd,
            MeetingRemainingUsd = meetingRemaining,
            MemberRemainingUsd = memberRemaining,
        };
    }

    /// <summary>
    /// 发言前预占估值 — 调用前必须先 Check 且 Allowed=true；本方法只记账不校验（保持职责单一）。
    /// </summary>
    /// <param name="budget">当前账本。</param>
    /// <param name="memberId">发言成员 ID。</param>
    /// <param name="estimatedCostUsd">预估成本（USD）；非正数不预占。</param>
    /// <returns>预占后的新账本。</returns>
    public static MeetingBudget Reserve(MeetingBudget budget, AgentId memberId, decimal estimatedCostUsd) {
        if (estimatedCostUsd <= 0m) return budget;
        return budget with {
            Reserved = budget.Reserved.SetItem(memberId, budget.ReservedOf(memberId) + estimatedCostUsd),
        };
    }

    /// <summary>
    /// 发言后冲正：释放该成员全部预占，按实际 token 记入会议与成员两级花费。
    /// <para>实际超出预占时不追回（回复已生成），但计入 SpentUsd，下一轮 Check 会被拦——硬上限体现在准入。</para>
    /// </summary>
    /// <param name="budget">含预占的账本。</param>
    /// <param name="memberId">发言成员 ID。</param>
    /// <param name="actualPromptTokens">实际输入 token 数。</param>
    /// <param name="actualCompletionTokens">实际输出 token 数。</param>
    /// <param name="promptCostPer1K">输入每 1K token 单价（USD）。</param>
    /// <param name="completionCostPer1K">输出每 1K token 单价（USD）。</param>
    /// <returns>冲正后的新账本。</returns>
    public static MeetingBudget Settle(
        MeetingBudget budget,
        AgentId memberId,
        int actualPromptTokens,
        int actualCompletionTokens,
        decimal promptCostPer1K,
        decimal completionCostPer1K) {
        var actual = EstimateCostUsd(actualPromptTokens, actualCompletionTokens, promptCostPer1K, completionCostPer1K);
        return budget with {
            SpentUsd = budget.SpentUsd + actual,
            MemberSpent = budget.MemberSpent.SetItem(memberId, budget.SpentOf(memberId) + actual),
            Reserved = budget.Reserved.Remove(memberId),
        };
    }

    /// <summary>取消预占（发言失败/成员掉线时回滚），不记花费。</summary>
    /// <param name="budget">含预占的账本。</param>
    /// <param name="memberId">发言成员 ID。</param>
    /// <returns>释放预占后的新账本。</returns>
    public static MeetingBudget Cancel(MeetingBudget budget, AgentId memberId) =>
        budget with { Reserved = budget.Reserved.Remove(memberId) };

    /// <summary>
    /// 累计一次连续错误（真实请求失败时调用），返回计数已被累加的账本。
    /// <para>成功发言后必须调用 <see cref="ResetErrors"/> 清零，否则偶发错误会被误判为「连续」。</para>
    /// </summary>
    /// <param name="budget">当前账本。</param>
    /// <param name="memberId">成员 ID。</param>
    /// <returns>计数 +1 后的账本。</returns>
    public static MeetingBudget RegisterError(MeetingBudget budget, AgentId memberId) =>
        budget with { MemberErrors = budget.MemberErrors.SetItem(memberId, budget.ErrorsOf(memberId) + 1) };

    /// <summary>清零成员连续错误计数（发言成功后调用）。</summary>
    /// <param name="budget">当前账本。</param>
    /// <param name="memberId">成员 ID。</param>
    /// <returns>计数清零后的账本；无记录时原样返回。</returns>
    public static MeetingBudget ResetErrors(MeetingBudget budget, AgentId memberId) =>
        budget.MemberErrors.ContainsKey(memberId)
            ? budget with { MemberErrors = budget.MemberErrors.Remove(memberId) }
            : budget;

    /// <summary>
    /// 把掉线判定落到账本：释放该成员预占 + 写掉线记录。
    /// <para>纯逻辑，不改成员 IsActive；调用方需把 memberId 作为 offlineMemberIds 传给
    /// <c>UpdateBudgetAsync</c>，通讯层据此置 IsActive=false（分层红线：账本不碰成员状态）。</para>
    /// </summary>
    /// <param name="budget">当前账本。</param>
    /// <param name="memberId">成员 ID。</param>
    /// <param name="status">掉线原因状态。</param>
    /// <param name="reason">面向提示的说明。</param>
    /// <param name="atUtc">发生时间（UTC）。</param>
    /// <returns>落好掉线记录的账本。</returns>
    public static MeetingBudget MarkOffline(
        MeetingBudget budget,
        AgentId memberId,
        PresenceStatus status,
        string reason,
        DateTime atUtc) {
        var record = new MemberOfflineRecord { Status = status, Reason = reason, AtUtc = atUtc };
        return Cancel(budget with { Offline = budget.Offline.SetItem(memberId, record) }, memberId);
    }

    /// <summary>恢复成员在线：移除掉线记录并清零连续错误（主持人恢复 / 充值后恢复）。</summary>
    /// <param name="budget">当前账本。</param>
    /// <param name="memberId">成员 ID。</param>
    /// <returns>恢复后的账本。</returns>
    public static MeetingBudget MarkOnline(MeetingBudget budget, AgentId memberId) =>
        ResetErrors(
            budget.Offline.ContainsKey(memberId)
                ? budget with { Offline = budget.Offline.Remove(memberId) }
                : budget,
            memberId);
}
