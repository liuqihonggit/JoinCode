namespace Core.Agents.Meeting;

/// <summary>
/// 会议运维动作结果 — 纯数据，斜杠命令与 MCP 工具共用（DSG061 §6.7）。
/// </summary>
public sealed record MeetingActionResult {
    /// <summary>是否成功。</summary>
    public bool Success { get; init; }

    /// <summary>失败原因（成功时为 null）。</summary>
    public string? Error { get; init; }

    /// <summary>面向用户的可读输出行。</summary>
    public IReadOnlyList<string> Lines { get; init; } = [];
}

/// <summary>
/// 成员模型画像的局部修改 — 只给要改的字段，其余保持原值。
/// </summary>
public sealed record MemberModelPatch {
    /// <summary>模型 ID（不传则保留原值）。</summary>
    public string? ModelId { get; init; }

    /// <summary>协议（不传则保留原值）。</summary>
    public string? Provider { get; init; }

    /// <summary>端点基地址（不传则保留原值）。</summary>
    public string? Endpoint { get; init; }

    /// <summary>密钥环境变量名；<see cref="PatchApiKeyEnv"/> 为 false 时忽略。</summary>
    public string? ApiKeyEnv { get; init; }

    /// <summary>是否本次显式设置密钥环境变量名（区分「不改」与「清空」）。</summary>
    public bool PatchApiKeyEnv { get; init; }

    /// <summary>成员额度上限（不传则保留原值）。</summary>
    public decimal? QuotaUsd { get; init; }

    /// <summary>是否本次显式设置成员额度（区分「不改」）。</summary>
    public bool PatchQuota { get; init; }
}

/// <summary>
/// 会议运维动作 — 充值 / 复会 / 换模型三个正交操作（DSG061 §6.7 决策）。
/// <para>抽出来的原因：这些逻辑原先只在 MCP 工具里，TUI 用户没有入口；命令层再写一份必然与工具层漂移。</para>
/// <para>零状态静态类，<see cref="ITeamManager"/> 由调用方传入。</para>
/// </summary>
public static class MeetingControl {
    /// <summary>
    /// 充值：<paramref name="memberId"/> 为空时给会议总池加钱，否则给该成员额度加钱。不改变在线状态。
    /// </summary>
    /// <param name="teamManager">团队管理器。</param>
    /// <param name="teamId">团队 ID。</param>
    /// <param name="amount">充值金额（必须为正）。</param>
    /// <param name="memberId">成员 ID（可选；为空表示会议总池）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>动作结果。</returns>
    public static async Task<MeetingActionResult> TopUpAsync(
        ITeamManager teamManager,
        TeamId teamId,
        decimal amount,
        string? memberId = null,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(teamManager);

        if (amount <= 0m) {
            return Fail($"充值金额必须为正数（收到 {amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}）");
        }

        var team = await teamManager.GetTeamAsync(teamId, cancellationToken).ConfigureAwait(false);
        if (team is null) {
            return Fail($"团队 {teamId} 不存在（/room ls 可查）");
        }

        var budget = await teamManager.GetBudgetAsync(teamId, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(memberId)) {
            var newTotal = budget.TotalUsd + amount;
            var updated = await teamManager.UpdateBudgetAsync(
                teamId, budget with { TotalUsd = newTotal }, null, cancellationToken).ConfigureAwait(false);
            if (!updated.Success) {
                return Fail(updated.ErrorMessage ?? "总池充值失败");
            }

            return Success(
                $"会议总池已充值 +{MeetingBudget.FormatUsd(amount)} USD",
                $"总池: {MeetingBudget.FormatUsd(budget.TotalUsd)} → {MeetingBudget.FormatUsd(newTotal)} USD · 剩余 {MeetingBudget.FormatUsd(newTotal - budget.SpentUsd - budget.ReservedTotal)} USD",
                "注意: 充值不改变在线状态。成员仍冻结时用 /room rejoin <成员> 让它回到座位。");
        }

        var trimmedId = memberId.Trim();
        var member = team.MemberDetails.FirstOrDefault(m => string.Equals(m.AgentId, trimmedId, StringComparison.Ordinal));
        if (member?.Model is not { } modelRef) {
            return Fail($"成员 {trimmedId} 不存在或未挂模型（只有装配过的会议成员才有模型画像）");
        }
        if (modelRef.QuotaUsd is not { } quota) {
            return Fail(
                $"成员 {trimmedId} 未设成员级额度（只受总池约束），无法单独充值",
                "处置: 不指定成员给总池充值（/room topup <金额>），或改 meeting.json 的 quota_usd 后重新装配");
        }

        var newQuota = quota + amount;
        var modelResult = await teamManager
            .SetMemberModelAsync(teamId, trimmedId, modelRef with { QuotaUsd = newQuota }, cancellationToken)
            .ConfigureAwait(false);
        if (!modelResult.Success) {
            return Fail(modelResult.ErrorMessage ?? "成员额度充值失败");
        }

        var spent = budget.SpentOf(trimmedId);
        return Success(
            $"成员 {trimmedId} 额度已充值 +{MeetingBudget.FormatUsd(amount)} USD",
            $"成员额度: {MeetingBudget.FormatUsd(quota)} → {MeetingBudget.FormatUsd(newQuota)} USD · 已花 {MeetingBudget.FormatUsd(spent)} · 可用 {MeetingBudget.FormatUsd(Math.Max(0m, newQuota - spent))} USD",
            member.IsActive
                ? "该成员在线，下一回合轮盘照常点名。"
                : "该成员当前冻结，用 /room rejoin <成员> 让它重新入座（充值不会自动复会）。");
    }

    /// <summary>
    /// 复会：清离线记录 + 清连续错误 + 重新激活，可选同时加额度。不做自动重试（冻结是有意止损）。
    /// </summary>
    /// <param name="teamManager">团队管理器。</param>
    /// <param name="teamId">团队 ID。</param>
    /// <param name="memberId">成员 ID。</param>
    /// <param name="addQuota">复会时追加的额度（0 表示只回座）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>动作结果。</returns>
    public static async Task<MeetingActionResult> RejoinAsync(
        ITeamManager teamManager,
        TeamId teamId,
        string memberId,
        decimal addQuota = 0m,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(teamManager);

        if (string.IsNullOrWhiteSpace(memberId)) {
            return Fail("要复会哪个成员？用法: /room rejoin <成员> [追加额度]");
        }
        var trimmedId = memberId.Trim();

        var team = await teamManager.GetTeamAsync(teamId, cancellationToken).ConfigureAwait(false);
        if (team is null) {
            return Fail($"团队 {teamId} 不存在（/room ls 可查）");
        }

        var member = team.MemberDetails.FirstOrDefault(m => string.Equals(m.AgentId, trimmedId, StringComparison.Ordinal));
        if (member is null) {
            return Fail($"代理 {trimmedId} 不是团队 {teamId} 的成员（/room who 可查成员表）");
        }

        var (quotaLine, quotaFailure) = await ApplyRejoinQuotaAsync(
            teamManager, teamId, trimmedId, member, addQuota, cancellationToken).ConfigureAwait(false);
        if (quotaFailure is not null) return quotaFailure;

        var budget = await teamManager.GetBudgetAsync(teamId, cancellationToken).ConfigureAwait(false);
        var offlineRecord = budget.OfflineOf(trimmedId);
        var restored = BudgetLedger.MarkOnline(budget, trimmedId);
        var budgetResult = await teamManager.UpdateBudgetAsync(teamId, restored, null, cancellationToken).ConfigureAwait(false);
        if (!budgetResult.Success) {
            return Fail(budgetResult.ErrorMessage ?? "清除离线条目失败");
        }

        var activeResult = await teamManager.SetMemberActiveAsync(teamId, trimmedId, true, cancellationToken).ConfigureAwait(false);
        if (!activeResult.Success) {
            return Fail(activeResult.ErrorMessage ?? "重新激活成员失败");
        }

        // 离线期间错过了什么：按离线时间点之后的房间消息计数（水位线不承担「已读游标」职责）。
        var missed = 0;
        if (offlineRecord is { } record) {
            var messages = await teamManager.GetTeamMessagesAsync(teamId, 200, cancellationToken).ConfigureAwait(false);
            missed = messages.Count(m => m.Timestamp > record.AtUtc);
        }

        return new MeetingActionResult {
            Success = true,
            Lines = BuildRejoinLines(trimmedId, quotaLine, offlineRecord, missed, member.IsActive),
        };
    }

    private static async Task<(string QuotaLine, MeetingActionResult? Failure)> ApplyRejoinQuotaAsync(
        ITeamManager teamManager,
        TeamId teamId,
        string trimmedId,
        TeamMemberInfo member,
        decimal addQuota,
        CancellationToken cancellationToken) {
        if (addQuota <= 0m) return (string.Empty, null);

        if (member.Model is not { } modelRef) {
            return (string.Empty, Fail($"成员 {trimmedId} 未挂模型，无法加额度", "先用 /room model <成员> <模型> 挂上模型"));
        }

        var oldQuota = modelRef.QuotaUsd;
        var newQuota = (oldQuota ?? 0m) + addQuota;
        var modelResult = await teamManager
            .SetMemberModelAsync(teamId, trimmedId, modelRef with { QuotaUsd = newQuota }, cancellationToken)
            .ConfigureAwait(false);
        if (!modelResult.Success) {
            return (string.Empty, Fail(modelResult.ErrorMessage ?? "加额度失败"));
        }

        var quotaLine = oldQuota is { } before
            ? $"成员额度: {MeetingBudget.FormatUsd(before)} → {MeetingBudget.FormatUsd(newQuota)} USD"
            : $"成员额度: 未单设 → {MeetingBudget.FormatUsd(newQuota)} USD（本次起该成员受成员级额度约束）";
        return (quotaLine, null);
    }

    private static List<string> BuildRejoinLines(
        string trimmedId,
        string quotaLine,
        MemberOfflineRecord? offlineRecord,
        int missed,
        bool wasActive) {
        var lines = new List<string> { $"成员 {trimmedId} 已复会（重新入座）" };
        if (quotaLine.Length > 0) {
            lines.Add(quotaLine);
        }
        if (offlineRecord is { } frozen) {
            lines.Add($"冻结原因: {frozen.Status} · {frozen.Reason}");
            lines.Add($"离线期间新消息: {missed} 条（自 {frozen.AtUtc.ToLocalTime():MM-dd HH:mm}）");
        } else if (wasActive) {
            lines.Add("该成员本就在线；连续错误计数已清零。");
        } else {
            lines.Add("此前无冻结记录（可能被手动停权），已重新激活。");
        }
        lines.Add($"下线期间的上下文不会丢：下一轮会把最近 {MeetingTurnRunner.ContextMessageLimit} 条消息带进提示词。");
        lines.Add("轮盘不插队——复会只是回到队列，这一回合轮到谁由当前游标决定。");
        return lines;
    }

    /// <summary>
    /// 改成员模型画像：换模型 / 修端点 / 改密钥变量名 / 设额度，不重建团队（换模型不丢历史）。
    /// </summary>
    /// <param name="teamManager">团队管理器。</param>
    /// <param name="teamId">团队 ID。</param>
    /// <param name="memberId">成员 ID。</param>
    /// <param name="patch">要改的字段。</param>
    /// <param name="isProtocolEnabled">协议是否命中已启用节点；null 表示不校验。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>动作结果。</returns>
    public static async Task<MeetingActionResult> SetModelAsync(
        ITeamManager teamManager,
        TeamId teamId,
        string memberId,
        MemberModelPatch patch,
        Func<string, bool>? isProtocolEnabled = null,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(teamManager);
        ArgumentNullException.ThrowIfNull(patch);

        if (string.IsNullOrWhiteSpace(memberId)) {
            return Fail("要改哪个成员？用法: /room model <成员> <模型> [端点]");
        }
        var trimmedId = memberId.Trim();

        var team = await teamManager.GetTeamAsync(teamId, cancellationToken).ConfigureAwait(false);
        if (team is null) {
            return Fail($"团队 {teamId} 不存在（/room ls 可查）");
        }

        var member = team.MemberDetails.FirstOrDefault(m => string.Equals(m.AgentId, trimmedId, StringComparison.Ordinal));
        if (member is null) {
            return Fail($"代理 {trimmedId} 不是团队 {teamId} 的成员");
        }

        var current = member.Model;
        var validationFailure = ValidateModelPatch(trimmedId, current, patch, isProtocolEnabled);
        if (validationFailure is not null) return validationFailure;

        var nextProvider = !string.IsNullOrWhiteSpace(patch.Provider) ? patch.Provider?.Trim() : current?.Provider;
        var nextModelId = string.IsNullOrWhiteSpace(patch.ModelId) ? current?.ModelId : patch.ModelId?.Trim();
        var nextApiKeyEnv = patch.PatchApiKeyEnv
            ? patch.ApiKeyEnv ?? string.Empty
            : current?.ApiKeyEnv ?? string.Empty;

        var nextRef = new ModelRef {
            Provider = nextProvider ?? string.Empty,
            ModelId = nextModelId ?? string.Empty,
            Endpoint = string.IsNullOrWhiteSpace(patch.Endpoint) ? current?.Endpoint : patch.Endpoint.Trim(),
            ApiKeyEnv = nextApiKeyEnv,
            QuotaUsd = patch.PatchQuota ? patch.QuotaUsd : current?.QuotaUsd,
        };

        var result = await teamManager.SetMemberModelAsync(teamId, trimmedId, nextRef, cancellationToken).ConfigureAwait(false);
        if (!result.Success) {
            return Fail(result.ErrorMessage ?? "更新成员模型失败");
        }

        return Success(
            $"成员 {trimmedId} 的模型画像已更新",
            $"  provider: {nextRef.Provider} · model: {nextRef.ModelId}",
            $"  endpoint: {(string.IsNullOrWhiteSpace(nextRef.Endpoint) ? "全局端点" : nextRef.Endpoint)}",
            $"  密钥环境变量: {(string.IsNullOrWhiteSpace(nextRef.ApiKeyEnv) ? "未设置（免密钥反代）" : nextRef.ApiKeyEnv)}",
            $"  成员额度: {(nextRef.QuotaUsd is { } q ? $"{MeetingBudget.FormatUsd(q)} USD" : "仅用总池")}",
            "改动下一回合生效；该成员的在线状态与历史记录不受影响。");
    }

    private static MeetingActionResult? ValidateModelPatch(
        string trimmedId, ModelRef? current, MemberModelPatch patch, Func<string, bool>? isProtocolEnabled) {
        if (current is null && (string.IsNullOrWhiteSpace(patch.ModelId) || string.IsNullOrWhiteSpace(patch.Provider))) {
            return Fail(
                $"成员 {trimmedId} 尚未挂模型，本次必须同时给模型与协议",
                "/room model alice deepseek-chat --provider openai-compatible");
        }

        var providerPatched = !string.IsNullOrWhiteSpace(patch.Provider);
        var nextProvider = providerPatched ? patch.Provider?.Trim() : current?.Provider;
        if (string.IsNullOrWhiteSpace(nextProvider)) {
            return Fail("成员没有可沿用的 provider", "/room model alice deepseek-chat --provider openai-compatible");
        }
        // 只校验本次显式切换的协议：成员已有 provider 是装配时认可的（如 deepseek），
        // 用户只想换模型时不该被「未知 provider」挡住。
        if (providerPatched
            && VendorKindExtensions.FromValue(nextProvider) is null
            && ProtocolKindExtensions.FromValue(nextProvider) is null) {
            return Fail($"未知 provider: {nextProvider}（可用: deepseek/openai 等供应商，或 openai-compatible / anthropic / azure / agnes 协议）");
        }
        if (providerPatched
            && ProtocolKindExtensions.FromValue(nextProvider) is not null
            && isProtocolEnabled is not null
            && !isProtocolEnabled(nextProvider)) {
            return Fail($"provider '{nextProvider}' 未命中已启用的 llm-providers 节点", "在 profile 的 llm-providers 里启用该协议，或换成已启用的协议");
        }
        if (!string.IsNullOrWhiteSpace(patch.Endpoint) && !ConnectionProfile.IsValidEndpoint(patch.Endpoint)) {
            return Fail($"endpoint 非法: {patch.Endpoint}", "填 http(s)://host[:port]/path 形式的完整 URL，端口可任意");
        }

        var nextModelId = string.IsNullOrWhiteSpace(patch.ModelId) ? current?.ModelId : patch.ModelId.Trim();
        if (string.IsNullOrWhiteSpace(nextModelId)) {
            return Fail("model 不能为空");
        }
        return null;
    }

    private static MeetingActionResult Fail(string error, params string[] hints) => new() {
        Success = false,
        Error = error,
        Lines = hints,
    };

    private static MeetingActionResult Success(params string[] lines) => new() {
        Success = true,
        Lines = lines,
    };
}
