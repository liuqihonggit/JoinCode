namespace Core.Agents.Meeting;

/// <summary>
/// 会议装配结果 — 纯数据载体，斜杠命令与 MCP 工具共用同一份装配输出（DSG061）。
/// </summary>
public sealed record MeetingAssemblyResult {
    /// <summary>是否装配成功。</summary>
    public bool Success { get; init; }

    /// <summary>装配出的团队 ID（失败时为 null）。</summary>
    public TeamId? TeamId { get; init; }

    /// <summary>会议名称。</summary>
    public string? MeetingName { get; init; }

    /// <summary>主持人成员 ID。</summary>
    public string? Moderator { get; init; }

    /// <summary>发言模式。</summary>
    public SpeakingMode Mode { get; init; } = SpeakingMode.FreeChat;

    /// <summary>会议总池额度（USD）。</summary>
    public decimal BudgetUsd { get; init; }

    /// <summary>水位线（连续沉默阈值）。</summary>
    public int Waterline { get; init; }

    /// <summary>成员 ID 顺序（即轮转顺序）。</summary>
    public IReadOnlyList<string> MemberIds { get; init; } = [];

    /// <summary>失败原因（成功时为 null）。</summary>
    public string? Error { get; init; }

    /// <summary>失败时的处置建议行（成功时为空）。</summary>
    public IReadOnlyList<string> Hints { get; init; } = [];

    /// <summary>装配成功后的回执行（供命令层 / 工具层直接打印）。</summary>
    public IReadOnlyList<string> Lines { get; init; } = [];
}

/// <summary>
/// 会议装配器 — 一份 <see cref="MeetingConfig"/> → 一个可开会的团队（DSG061 / ADR 0204）。
/// <para>抽出来的原因：装配逻辑原先只在 <c>meeting_apply</c> 工具里，用户从 TUI 敲斜杠命令时无路可走；
/// 两处各写一份必然漂移，所以下沉为服务层零件，工具层与命令层都调这里。</para>
/// <para>零状态静态类：<see cref="ITeamManager"/> 由调用方传入，便于确定性单测。</para>
/// </summary>
public static class MeetingAssembler {
    /// <summary>
    /// 解析发言模式文本；无法识别返回 false（调用方决定是拒绝还是降级）。
    /// </summary>
    /// <param name="raw">用户写的模式文本（round_robin / debate / free_chat / free）。</param>
    /// <param name="mode">解析结果。</param>
    /// <returns>识别成功返回 true。</returns>
    public static bool TryParseSpeakingMode(string? raw, out SpeakingMode mode) {
        switch (raw?.Trim().ToLowerInvariant()) {
            case "round_robin":
            case "roundrobin":
            case "debate":
                mode = SpeakingMode.RoundRobin;
                return true;
            case "free_chat":
            case "freechat":
            case "free":
                mode = SpeakingMode.FreeChat;
                return true;
            default:
                mode = SpeakingMode.FreeChat;
                return false;
        }
    }

    /// <summary>
    /// 按配置装配会议：建团队 → 逐成员挂模型画像 → 设发言模式 → 设会议总池。
    /// <para>所有失败路径都在建团队之前或逐字段校验之后返回，不留半配置的半成品团队
    /// （唯一的例外是 <see cref="ITeamManager.SetMemberModelAsync"/> 中途失败，此时团队已建，错误信息里带团队 ID 便于清理）。</para>
    /// </summary>
    /// <param name="teamManager">团队管理器。</param>
    /// <param name="config">会议配置（已通过校验）。</param>
    /// <param name="sourceLabel">配置来源标签（写进团队描述，便于排查）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>装配结果。</returns>
    public static async Task<MeetingAssemblyResult> AssembleAsync(
        ITeamManager teamManager,
        MeetingConfig config,
        string sourceLabel,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(teamManager);
        ArgumentNullException.ThrowIfNull(config);
        var memberIds = config.Members
            .Select(m => m.Id?.Trim())
            .OfType<string>()
            .Where(id => id.Length > 0)
            .ToList();
        if (config.MeetingName is not { } rawName || rawName.Trim().Length == 0 || memberIds.Count == 0) {
            return Fail("缺少会议名称或成员（校验器未拦截，属内部缺陷）");
        }
        var meetingName = rawName.Trim();
        // 开关预检必须在建团队之前：先失败，不留半配置的孤儿团队（真机踩过）。
        var mode = TryParseSpeakingMode(config.SpeakingMode, out var parsedMode) ? parsedMode : SpeakingMode.FreeChat;
        if (mode == SpeakingMode.RoundRobin && !JccFeatureFlags.TeamRoundRobinEnabled) {
            return Fail(
                "轮盘辩论模式未启用：请设置环境变量 JCC_TEAM_ROUND_ROBIN=1，或把 speaking_mode 改为 free_chat",
                "export JCC_TEAM_ROUND_ROBIN=1 后重开终端（Windows PowerShell: $env:JCC_TEAM_ROUND_ROBIN=\"1\"）");
        }

        var conflict = await teamManager.GetTeamByNameAsync(meetingName, cancellationToken).ConfigureAwait(false);
        if (conflict is not null) return BuildNameConflictFailure(meetingName, conflict.TeamId);

        var created = await teamManager.CreateTeamAsync(
            meetingName,
            string.IsNullOrWhiteSpace(sourceLabel) ? "meeting.json" : sourceLabel,
            memberIds,
            cancellationToken).ConfigureAwait(false);
        if (created is not { Success: true, Data: { } team }) return Fail(created?.ErrorMessage ?? "创建团队失败");

        var attachFailure = await AttachMemberModelsAsync(teamManager, team.TeamId, config.Members, cancellationToken).ConfigureAwait(false);
        if (attachFailure is not null) return attachFailure;

        var moderator = config.Members
            .FirstOrDefault(m => m.Role?.Contains("moderator", StringComparison.OrdinalIgnoreCase) == true)?.Id?.Trim()
            ?? memberIds[0];
        var modeResult = await teamManager.SetSpeakingModeAsync(team.TeamId, mode, AgentId.From(moderator), cancellationToken).ConfigureAwait(false);
        if (!modeResult.Success) {
            return Fail(modeResult.ErrorMessage ?? "设置发言模式失败", $"团队 {team.TeamId} 已创建但模式未设置");
        }

        var budgetUsd = config.BudgetUsd ?? MeetingConfigValidator.DefaultBudgetUsd;
        var budgetFailure = await ApplyMeetingBudgetAsync(teamManager, team.TeamId, budgetUsd, cancellationToken).ConfigureAwait(false);
        if (budgetFailure is not null) return budgetFailure;

        var waterline = config.Waterline ?? MeetingConfigValidator.DefaultWaterline;
        var lines = BuildLines(config, team.TeamId, mode, moderator, budgetUsd, waterline, memberIds);
        return new MeetingAssemblyResult {
            Success = true,
            TeamId = team.TeamId,
            MeetingName = meetingName,
            Moderator = moderator,
            Mode = mode,
            BudgetUsd = budgetUsd,
            Waterline = waterline,
            MemberIds = memberIds,
            Lines = lines,
        };
    }

    private static MeetingAssemblyResult BuildNameConflictFailure(string meetingName, TeamId teamId) {
        // 同名会议不能静默复用：复用会改写既有团队的历史与账本，重建又会丢历史，两条都不能替用户决定。
        return Fail(
            $"会议名 '{meetingName}' 已被团队 {teamId} 占用（团队名唯一）",
            $"只改额度/复会: /room topup、/room rejoin（工具 team_top_up / team_rejoin_member），团队 {teamId}",
            $"改成员模型或端点: /room model（工具 team_set_member_model），团队 {teamId}",
            "要换一套成员/配置: 改 meeting.json 的 meeting_name 再装配（新团队，历史从零开始）",
            $"要清空重来: 先删除团队 {teamId} 再装配（历史与账本一并删除）");
    }

    private static async Task<MeetingAssemblyResult?> AttachMemberModelsAsync(
        ITeamManager teamManager, TeamId teamId, List<MeetingMemberConfig> members, CancellationToken cancellationToken) {
        foreach (var member in members) {
            if (member.Id is not { } memberId || member.Provider is not { } provider
                || member.Model is not { } modelId || member.ApiKeyEnv is not { } apiKeyEnv) {
                return Fail($"成员 {member.Id} 缺必填字段（校验器未拦截，属内部缺陷）");
            }
            var modelRef = new ModelRef {
                Provider = provider.Trim(),
                ModelId = modelId.Trim(),
                Endpoint = member.Endpoint?.Trim(),
                ApiKeyEnv = apiKeyEnv.Trim(),
                QuotaUsd = member.QuotaUsd,
            };
            var attached = await teamManager.SetMemberModelAsync(teamId, AgentId.From(memberId.Trim()), modelRef, cancellationToken).ConfigureAwait(false);
            if (!attached.Success) {
                return Fail(
                    $"成员 {memberId} 挂模型失败: {attached.ErrorMessage}",
                    $"团队 {teamId} 已创建但配置不完整，可用 team_delete 清掉后重试");
            }
        }
        return null;
    }

    private static async Task<MeetingAssemblyResult?> ApplyMeetingBudgetAsync(
        ITeamManager teamManager, TeamId teamId, decimal budgetUsd, CancellationToken cancellationToken) {
        var budget = await teamManager.GetBudgetAsync(teamId, cancellationToken).ConfigureAwait(false);
        var budgetResult = await teamManager.UpdateBudgetAsync(
            teamId, budget with { TotalUsd = budgetUsd }, null, cancellationToken).ConfigureAwait(false);
        if (!budgetResult.Success) {
            return Fail(budgetResult.ErrorMessage ?? "设置会议预算失败", $"团队 {teamId} 已创建但预算未设置");
        }
        return null;
    }


    /// <summary>
    /// 装配成功回执 — 面向用户的可读文本（命令层直接打印，工具层原样透出）。
    /// </summary>
    private static List<string> BuildLines(
        MeetingConfig config,
        TeamId teamId,
        SpeakingMode mode,
        string moderator,
        decimal budgetUsd,
        int waterline,
        IReadOnlyList<string> memberIds) {
        var lines = new List<string> {
            $"会议已装配 · {config.MeetingName}",
            $"团队: {teamId}",
            $"模式: {(mode == SpeakingMode.RoundRobin ? "轮盘辩论 (round_robin)" : "自由聊天 (free_chat)")} · 主持人: {moderator}",
            $"总池: {MeetingBudget.FormatUsd(budgetUsd)} USD · 成员级额度按配置各自约束",
            $"轮转发言顺序（按配置文件顺序）: {string.Join(" → ", memberIds)}",
            $"水位线: {waterline}（连续沉默 {waterline} 次后轮盘会提示；建议 export JCC_TEAM_WATERLINE={waterline} 保持一致）",
            "成员:",
        };
        foreach (var member in config.Members) {
            var quota = member.QuotaUsd is { } q ? $"{MeetingBudget.FormatUsd(q)} USD" : "仅用总池";
            var endpoint = string.IsNullOrWhiteSpace(member.Endpoint) ? "(供应商默认端点)" : member.Endpoint;
            lines.Add($"  · {member.Id} — {member.Model} @ {endpoint}（额度 {quota}，密钥环境变量 {member.ApiKeyEnv}）");
        }
        lines.Add("密钥只存环境变量名，未落明文。");
        return lines;
    }

    private static MeetingAssemblyResult Fail(string error, params string[] hints) => new() {
        Success = false,
        Error = error,
        Hints = hints,
    };
}
