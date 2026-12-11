

namespace Core.Agents.ToolHandlers;

/// <summary>
/// 团队工具处理器 - 提供团队管理功能
/// </summary>
[McpToolDispatch(ToolCategory.Team)]
public class TeamToolHandlers {
    private readonly ITeamManager _teamManager;
    private readonly ITelemetryService? _telemetryService;
    private readonly IFileSystem? _fileSystem;
    private readonly MeetingTurnRunner? _meetingTurnRunner;
    private readonly Func<string, bool>? _isProtocolEnabled;

    /// <summary>
    /// 构造团队工具处理器
    /// </summary>
    /// <param name="teamManager">团队管理器</param>
    /// <param name="telemetryService">遥测服务（可选）</param>
    /// <param name="fileSystem">文件系统抽象（会议配置读取用；未注入时 meeting_apply 明确报错）</param>
    /// <param name="queryServiceFactory">查询服务工厂（team_run_turn 真实发请求用；未注入时该工具明确报错）</param>
    /// <param name="providerDeclaration">LLM 供应商启用声明（profile 的 llm-providers 契约）；未注入时不做「已启用」校验</param>
    public TeamToolHandlers(
        ITeamManager teamManager,
        ITelemetryService? telemetryService = null,
        IFileSystem? fileSystem = null,
        IQueryServiceFactory? queryServiceFactory = null,
        LlmProviderDeclaration? providerDeclaration = null) {
        _teamManager = teamManager ?? throw new ArgumentNullException(nameof(teamManager));
        _telemetryService = telemetryService;
        _fileSystem = fileSystem;
        _isProtocolEnabled = BuildProtocolGate(providerDeclaration);
        // 回合执行器随处理器常驻：同团队在途占位（CAS 令牌）要跨调用生效，不能每次新建。
        _meetingTurnRunner = queryServiceFactory is null
            ? null
            : new MeetingTurnRunner(teamManager, queryServiceFactory, isProtocolEnabled: _isProtocolEnabled);
    }

    /// <summary>
    /// 把「已启用声明」投影成字符串判定委托；未知协议返回 true（由执行器单独报「不是已知协议」，避免两处给不同结论）。
    /// </summary>
    private static Func<string, bool>? BuildProtocolGate(LlmProviderDeclaration? declaration) {
        if (declaration is null) return null;
        return protocol => {
            var kind = ProtocolKindExtensions.FromValue(protocol);
            return kind is null || declaration.IsEnabled(kind.Value);
        };
    }

    /// <summary>
    /// 创建团队
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamCreate, "Create a new team", "team")]
    public async Task<ToolResult> TeamCreateAsync(
        [McpToolParameter("Team name")] string team_name,
        [McpToolParameter("Team description (optional)", Required = false)] string? description = null,
        [McpToolParameter("Initial member list (optional)", Required = false)] List<string>? initial_members = null,
        CancellationToken cancellationToken = default) {
        var command = new TeamCreateCommand(team_name, description, initial_members);
        var validationError = ValidateCommand(command);
        if (validationError != null) {
            var diag = BuildValidationDiagnostic("team_create", validationError);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var result = await _teamManager.CreateTeamAsync(
            command.TeamName,
            command.Description,
            command.InitialMembers,
            cancellationToken).ConfigureAwait(false);

        if (!result.Success) {
            RecordTeamMetrics("create", "failed");
            var errorMessage = result.ErrorMessage ?? L.T(StringKey.TeamCreateFailed);
            var diag = BuildOperationFailedDiagnostic("team_create", errorMessage);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var response = FormatTeamResponse(result.Data ?? throw new InvalidOperationException("Team creation succeeded but no data was returned."), L.T(StringKey.TeamCreated));
        RecordTeamMetrics("create", "ok");
        return ToolResultBuilder.Success().WithText(response).Build();
    }

    /// <summary>
    /// 删除团队
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamDelete, "Delete a team", "team")]
    public async Task<ToolResult> TeamDeleteAsync(
        [McpToolParameter("Team ID")] string team_id,
        CancellationToken cancellationToken = default) {
        var command = new TeamDeleteCommand(team_id);
        var validationError = ValidateCommand(command);
        if (validationError != null) {
            var diag = BuildValidationDiagnostic("team_delete", validationError);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var result = await _teamManager.DeleteTeamAsync(command.TeamId, cancellationToken).ConfigureAwait(false);

        if (!result.Success) {
            var errorMessage = result.ErrorMessage ?? L.T(StringKey.TeamDeleteFailed);
            var diag = BuildOperationFailedDiagnostic("team_delete", errorMessage);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var response = L.T(StringKey.TeamDeleted, command.TeamId);
        return ToolResultBuilder.Success().WithText(response).Build();
    }

    /// <summary>
    /// 获取团队信息
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamGet, "Get team information", "team")]
    public async Task<ToolResult> TeamGetAsync(
        [McpToolParameter("Team ID")] string team_id,
        CancellationToken cancellationToken = default) {
        var command = new TeamGetCommand(team_id);
        var validationError = ValidateCommand(command);
        if (validationError != null) {
            var diag = BuildValidationDiagnostic("team_get", validationError);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var team = await _teamManager.GetTeamAsync(command.TeamId, cancellationToken).ConfigureAwait(false);

        if (team == null) {
            var diag = BuildTeamNotFoundDiagnostic(command.TeamId);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var response = FormatTeamResponse(team, L.T(StringKey.TeamInfo));
        return ToolResultBuilder.Success().WithText(response).Build();
    }

    /// <summary>
    /// 列出所有团队
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamList, "List all teams", "team")]
    public async Task<ToolResult> TeamListAsync(
        CancellationToken cancellationToken = default) {
        var teams = await _teamManager.ListTeamsAsync(cancellationToken).ConfigureAwait(false);

        var response = new System.Text.StringBuilder();
        response.AppendLine(L.T(StringKey.TeamListCount, teams.Count));
        response.AppendLine();

        if (teams.Count == 0) {
            response.AppendLine(L.T(StringKey.NoTeams));
        } else {
            foreach (var team in teams) {
                response.AppendLine(FormatTeamSummary(team));
            }
        }

        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// 添加团队成员
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamAddMember, "Add team member", "team")]
    public async Task<ToolResult> TeamAddMemberAsync(
        [McpToolParameter("Team ID")] string team_id,
        [McpToolParameter("Agent ID")] string agent_id,
        CancellationToken cancellationToken = default) {
        var command = new TeamAddMemberCommand(team_id, agent_id);
        var validationError = ValidateCommand(command);
        if (validationError != null) {
            var diag = BuildValidationDiagnostic("team_add_member", validationError);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var result = await _teamManager.AddTeamMemberAsync(
            command.TeamId,
            command.AgentId,
            cancellationToken).ConfigureAwait(false);

        if (!result.Success) {
            var errorMessage = result.ErrorMessage ?? L.T(StringKey.AddMemberFailed);
            var diag = BuildOperationFailedDiagnostic("team_add_member", errorMessage);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var response = L.T(StringKey.MemberAdded, command.TeamId, command.AgentId);
        return ToolResultBuilder.Success().WithText(response).Build();
    }

    /// <summary>
    /// 移除团队成员
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamRemoveMember, "Remove team member", "team")]
    public async Task<ToolResult> TeamRemoveMemberAsync(
        [McpToolParameter("Team ID")] string team_id,
        [McpToolParameter("Agent ID")] string agent_id,
        CancellationToken cancellationToken = default) {
        var command = new TeamRemoveMemberCommand(team_id, agent_id);
        var validationError = ValidateCommand(command);
        if (validationError != null) {
            var diag = BuildValidationDiagnostic("team_remove_member", validationError);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var result = await _teamManager.RemoveTeamMemberAsync(
            command.TeamId,
            command.AgentId,
            cancellationToken).ConfigureAwait(false);

        if (!result.Success) {
            var errorMessage = result.ErrorMessage ?? L.T(StringKey.RemoveMemberFailed);
            var diag = BuildOperationFailedDiagnostic("team_remove_member", errorMessage);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var response = L.T(StringKey.MemberRemoved, command.TeamId, command.AgentId);
        return ToolResultBuilder.Success().WithText(response).Build();
    }

    /// <summary>
    /// 发送团队消息
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamSendMessage, "Send team message", "team")]
    public async Task<ToolResult> TeamSendMessageAsync(
        [McpToolParameter("Team ID")] string team_id,
        [McpToolParameter("Sender ID")] string sender_id,
        [McpToolParameter("Message content")] string content,
        [McpToolParameter("Message type (optional)", Required = false)] string? message_type = null,
        CancellationToken cancellationToken = default) {
        var command = new TeamSendMessageCommand(team_id, sender_id, content, message_type);
        var validationError = ValidateCommand(command);
        if (validationError != null) {
            var diag = BuildValidationDiagnostic("team_send_message", validationError);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var result = await _teamManager.SendMessageAsync(
            command.TeamId,
            command.SenderId,
            command.Content,
            command.MessageType,
            cancellationToken).ConfigureAwait(false);

        if (!result.Success) {
            RecordTeamMetrics("send_message", "failed");
            var errorMessage = result.ErrorMessage ?? L.T(StringKey.SendMessageFailed);
            var diag = BuildOperationFailedDiagnostic("team_send_message", errorMessage);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var response = L.T(StringKey.MessageSentToTeam, command.TeamId, command.SenderId);
        RecordTeamMetrics("send_message", "ok");
        return ToolResultBuilder.Success().WithText(response).Build();
    }

    /// <summary>
    /// 发送私信
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamSendDirectMessage, "Send direct message to specified agent", "team")]
    public async Task<ToolResult> TeamSendDirectMessageAsync(
        [McpToolParameter("Target agent ID")] string target_agent_id,
        [McpToolParameter("Sender ID")] string sender_id,
        [McpToolParameter("Message content")] string content,
        [McpToolParameter("Message type (optional)", Required = false)] string? message_type = null,
        CancellationToken cancellationToken = default) {
        var command = new TeamSendDirectMessageCommand(target_agent_id, sender_id, content, message_type);
        var validationError = ValidateCommand(command);
        if (validationError != null) {
            var diag = BuildValidationDiagnostic("team_send_direct_message", validationError);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var result = await _teamManager.SendMessageToAgentAsync(
            command.TargetAgentId,
            command.SenderId,
            command.Content,
            command.MessageType,
            cancellationToken).ConfigureAwait(false);

        if (!result.Success) {
            var errorMessage = result.ErrorMessage ?? L.T(StringKey.DirectMessageFailed);
            var diag = BuildOperationFailedDiagnostic("team_send_direct_message", errorMessage);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var response = L.T(StringKey.DirectMessageSent, command.TargetAgentId, command.SenderId);
        return ToolResultBuilder.Success().WithText(response).Build();
    }

    /// <summary>
    /// 广播消息
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamBroadcast, "Broadcast message to team members", "team")]
    public async Task<ToolResult> TeamBroadcastAsync(
        [McpToolParameter("Team ID")] string team_id,
        [McpToolParameter("Sender ID")] string sender_id,
        [McpToolParameter("Message content")] string content,
        [McpToolParameter("Message type (optional)", Required = false)] string? message_type = null,
        CancellationToken cancellationToken = default) {
        var command = new TeamBroadcastMessageCommand(team_id, sender_id, content, message_type);
        var validationError = ValidateCommand(command);
        if (validationError != null) {
            var diag = BuildValidationDiagnostic("team_broadcast", validationError);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var result = await _teamManager.BroadcastMessageAsync(
            command.TeamId,
            command.SenderId,
            command.Content,
            command.MessageType,
            cancellationToken).ConfigureAwait(false);

        if (!result.Success) {
            var errorMessage = result.ErrorMessage ?? L.T(StringKey.BroadcastFailed);
            var diag = BuildOperationFailedDiagnostic("team_broadcast", errorMessage);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var response = L.T(StringKey.BroadcastSent, command.TeamId, command.SenderId);
        return ToolResultBuilder.Success().WithText(response).Build();
    }

    /// <summary>
    /// 获取团队消息
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamGetMessages, "Get team message history", "team")]
    public async Task<ToolResult> TeamGetMessagesAsync(
        [McpToolParameter("Team ID")] string team_id,
        [McpToolParameter("Message count limit (optional, default 50)", Required = false)] int? limit = null,
        CancellationToken cancellationToken = default) {
        var command = new TeamGetMessagesCommand(team_id, limit);
        var validationError = ValidateCommand(command);
        if (validationError != null) {
            var diag = BuildValidationDiagnostic("team_get_messages", validationError);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var messages = await _teamManager.GetTeamMessagesAsync(
            command.TeamId,
            command.Limit ?? 50,
            cancellationToken).ConfigureAwait(false);

        var response = new System.Text.StringBuilder();
        response.AppendLine(L.T(StringKey.TeamMessageHistory, command.TeamId));
        response.AppendLine(L.T(StringKey.MessageCount, messages.Count));
        response.AppendLine();

        if (messages.Count == 0) {
            response.AppendLine(L.T(StringKey.NoMessages));
        } else {
            foreach (var message in messages.OrderBy(m => m.Timestamp)) {
                response.AppendLine($"[{message.Timestamp:HH:mm:ss}] {message.SenderId}: {message.Content}");
            }
        }

        return ToolResultBuilder.Success().WithText(response.ToString()).Build();
    }

    /// <summary>设置发言模式（仅群主/管理员）— DSG060 / ADR 0203。</summary>
    [McpTool(TeamToolNameEnumConstants.TeamSetSpeakingMode, "Set room speaking mode (free_chat/round_robin)", "team")]
    public async Task<ToolResult> TeamSetSpeakingModeAsync(
        [McpToolParameter("Team ID")] string team_id,
        [McpToolParameter("Speaking mode: free_chat or round_robin")] string mode,
        [McpToolParameter("Moderator agent ID (owner/admin)")] string moderator_id,
        CancellationToken cancellationToken = default) {
        if (!TryParseSpeakingMode(mode, out var parsed)) {
            var diag = BuildValidationDiagnostic("team_set_speaking_mode", $"未知发言模式: {mode}（可选: free_chat / round_robin）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
        var result = await _teamManager.SetSpeakingModeAsync(team_id, parsed, moderator_id, cancellationToken).ConfigureAwait(false);
        if (!result.Success) {
            var diag = BuildOperationFailedDiagnostic("team_set_speaking_mode", result.ErrorMessage ?? "设置失败");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
        var text = $"发言模式已切换为 {FormatSpeakingMode(parsed)}\n房间: {team_id}";
        return ToolResultBuilder.Success().WithText(text).Build();
    }

    /// <summary>查询发言模式 — DSG060 / ADR 0203。</summary>
    [McpTool(TeamToolNameEnumConstants.TeamGetSpeakingMode, "Get room speaking mode", "team")]
    public async Task<ToolResult> TeamGetSpeakingModeAsync(
        [McpToolParameter("Team ID")] string team_id,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(team_id)) {
            var diag = BuildValidationDiagnostic("team_get_speaking_mode", "team_id 不能为空");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
        var mode = await _teamManager.GetSpeakingModeAsync(team_id, cancellationToken).ConfigureAwait(false);
        var text = $"房间 {team_id} 发言模式: {FormatSpeakingMode(mode)}";
        return ToolResultBuilder.Success().WithText(text).Build();
    }

    /// <summary>推进一轮轮盘，返回被点名者上下文+水位+选项 — DSG060 / ADR 0203。</summary>
    [McpTool(TeamToolNameEnumConstants.TeamAdvanceRound, "Advance fair round-robin and get speaker context", "team")]
    public async Task<ToolResult> TeamAdvanceRoundAsync(
        [McpToolParameter("Team ID")] string team_id,
        CancellationToken cancellationToken = default) {
        var result = await _teamManager.AdvanceRoundAsync(team_id, cancellationToken, JccFeatureFlags.TeamWaterline).ConfigureAwait(false);
        if (!result.Success) {
            var diag = BuildOperationFailedDiagnostic("team_advance_round", result.ErrorMessage ?? "推进失败");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
        var text = result.Data is null ? "无可推进的轮次（成员为空）" : FormatRoundTurn(result.Data);
        return ToolResultBuilder.Success().WithText(text).Build();
    }

    /// <summary>提交发言选择（发言/沉默/让贤）— DSG060 / ADR 0203。</summary>
    [McpTool(TeamToolNameEnumConstants.TeamSpeechChoice, "Submit speech choice: speak/silent/yield", "team")]
    public async Task<ToolResult> TeamSpeechChoiceAsync(
        [McpToolParameter("Team ID")] string team_id,
        [McpToolParameter("Speaker agent ID")] string speaker_id,
        [McpToolParameter("Choice: speak / silent / yield")] string choice,
        [McpToolParameter("Content (required when choice=speak)", Required = false)] string? content = null,
        CancellationToken cancellationToken = default) {
        if (!TryParseSpeechChoice(choice, out var parsed)) {
            var diag = BuildValidationDiagnostic("team_speech_choice", $"未知选择: {choice}（可选: speak / silent / yield）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
        var result = await _teamManager.SubmitSpeechAsync(team_id, speaker_id, parsed, content, cancellationToken).ConfigureAwait(false);
        if (!result.Success) {
            var diag = BuildOperationFailedDiagnostic("team_speech_choice", result.ErrorMessage ?? "提交失败");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
        var action = parsed switch {
            SpeechChoice.Speak => "已发言并广播",
            SpeechChoice.StaySilent => "已沉默（轮盘前进，形成乱序）",
            _ => "已让贤（转下一位）",
        };
        var text = $"{action} · 成员: {speaker_id}\n房间: {team_id}";
        return ToolResultBuilder.Success().WithText(text).Build();
    }

    /// <summary>查看会议预算与成员额度/在线状态（meeting-brief）— DSG061 / ADR 0204。</summary>
    [McpTool(TeamToolNameEnumConstants.TeamGetBudget, "Get meeting budget brief with member quota and presence", "team")]
    public async Task<ToolResult> TeamGetBudgetAsync(
        [McpToolParameter("Team ID")] string team_id,
        CancellationToken cancellationToken = default) {
        var budget = await _teamManager.GetBudgetAsync(team_id, cancellationToken).ConfigureAwait(false);
        var team = await _teamManager.GetTeamAsync(team_id, cancellationToken).ConfigureAwait(false);
        var members = (team?.MemberDetails ?? []).Select(m => {
            var offline = budget.Offline.TryGetValue(m.AgentId, out var record) ? record : null;
            return new BriefMember {
                AgentId = m.AgentId,
                Role = m.Role,
                QuotaUsd = m.Model?.QuotaUsd,
                IsActive = m.IsActive,
                Status = offline?.Status ?? PresenceStatus.Active,
                OfflineReason = offline?.Reason,
            };
        }).ToList();
        var brief = MeetingBrief.Build(budget, members);
        var text = "会议预算简报\n" + string.Join("\n", brief.Lines);
        return ToolResultBuilder.Success().WithText(text).Build();
    }

    /// <summary>发言前预算准入检查（BudgetLedger.Check + PresencePolicy.Decide，不落状态）— DSG061 / ADR 0204。</summary>
    [McpTool(TeamToolNameEnumConstants.TeamBudgetCheck, "Preflight budget check for a member speech", "team")]
    public async Task<ToolResult> TeamBudgetCheckAsync(
        [McpToolParameter("Team ID")] string team_id,
        [McpToolParameter("Speaker agent ID")] string member_id,
        [McpToolParameter("Estimated cost in USD")] string estimated_cost_usd,
        CancellationToken cancellationToken = default) {
        if (!decimal.TryParse(estimated_cost_usd, out var cost) || cost < 0m) {
            var diag = BuildValidationDiagnostic("team_budget_check", $"预估成本非法: {estimated_cost_usd}（应为非负数字，如 0.05）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
        var team = await _teamManager.GetTeamAsync(team_id, cancellationToken).ConfigureAwait(false);
        var member = team?.MemberDetails.FirstOrDefault(m => m.AgentId == member_id);
        var quota = member?.Model?.QuotaUsd;
        var budget = await _teamManager.GetBudgetAsync(team_id, cancellationToken).ConfigureAwait(false);
        var decision = BudgetLedger.Check(budget, member_id, quota, cost);
        var verdict = PresencePolicy.Decide(decision, 0);
        var text = decision.Allowed
            ? $"准入通过 · 成员: {member_id}\n预估: {cost:F4} USD\n" +
              $"成员剩余: {(decision.MemberRemainingUsd is { } r ? $"{r:F4} USD" : "未单设")}\n会议池剩余: {decision.MeetingRemainingUsd:F4} USD"
            : $"准入拒绝 · 成员: {member_id}\n层级: {decision.Shortfall}\n{verdict.Reason}";
        return ToolResultBuilder.Success().WithText(text).Build();
    }

    /// <summary>标记成员掉线并落账本（释放预占 + 置 is_active=false）— DSG061 / ADR 0204。</summary>
    [McpTool(TeamToolNameEnumConstants.TeamMarkOffline, "Mark a member offline with reason", "team")]
    public async Task<ToolResult> TeamMarkOfflineAsync(
        [McpToolParameter("Team ID")] string team_id,
        [McpToolParameter("Member agent ID")] string member_id,
        [McpToolParameter("Reason status: quota_exhausted / too_many_errors / manual")] string status,
        [McpToolParameter("Reason detail", Required = false)] string? reason = null,
        CancellationToken cancellationToken = default) {
        if (!TryParsePresenceStatus(status, out var parsed)) {
            var diag = BuildValidationDiagnostic("team_mark_offline", $"未知状态: {status}（可选: quota_exhausted / too_many_errors / manual）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
        var budget = await _teamManager.GetBudgetAsync(team_id, cancellationToken).ConfigureAwait(false);
        var record = new MemberOfflineRecord {
            Status = parsed,
            Reason = string.IsNullOrWhiteSpace(reason) ? $"成员被标记掉线：{parsed}" : reason,
            AtUtc = DateTime.UtcNow,
        };
        var newBudget = BudgetLedger.Cancel(budget with {
            Offline = budget.Offline.SetItem(member_id, record),
        }, member_id);
        var result = await _teamManager.UpdateBudgetAsync(team_id, newBudget, [member_id], cancellationToken).ConfigureAwait(false);
        if (!result.Success) {
            var diag = BuildOperationFailedDiagnostic("team_mark_offline", result.ErrorMessage ?? "标记失败");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
        var text = $"成员 {member_id} 已掉线（{parsed}）· 轮盘将自动跳过\n原因: {record.Reason}";
        return ToolResultBuilder.Success().WithText(text).Build();
    }

    /// <summary>
    /// 充值：给会议总池或某成员额度加钱（不改变在线状态）— DSG061 §6.6。
    /// <para>与 <see cref="TeamRejoinMemberAsync"/> 分工：充值负责「有钱」，复会负责「回到座位」，两件事分开避免误操作。</para>
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamTopUp, "Top up the meeting pool (omit member_id) or one member's quota (member_id). Does not change who is online", "team")]
    public async Task<ToolResult> TeamTopUpAsync(
        [McpToolParameter("Team ID")] string team_id,
        [McpToolParameter("Amount to add in USD, e.g. 5 or 0.5")] string amount_usd,
        [McpToolParameter("Member agent ID (optional; omit to top up the meeting pool)", Required = false)] string? member_id = null,
        CancellationToken cancellationToken = default) {
        if (!decimal.TryParse(amount_usd, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0m) {
            var diag = BuildValidationDiagnostic("team_top_up", $"充值金额非法: {amount_usd}（应为正数，如 5 或 0.5）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var team = await _teamManager.GetTeamAsync(team_id, cancellationToken).ConfigureAwait(false);
        if (team is null) {
            var diag = BuildOperationFailedDiagnostic("team_top_up", $"团队 {team_id} 不存在（team_list 可查）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var budget = await _teamManager.GetBudgetAsync(team_id, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(member_id)) {
            var newTotal = budget.TotalUsd + amount;
            var updated = await _teamManager.UpdateBudgetAsync(
                team_id, budget with { TotalUsd = newTotal }, null, cancellationToken).ConfigureAwait(false);
            if (!updated.Success) {
                var diag = BuildOperationFailedDiagnostic("team_top_up", updated.ErrorMessage ?? "总池充值失败");
                return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
            }
            var text = $"会议总池已充值 +{MeetingBudget.FormatUsd(amount)} USD\n" +
                       $"总池: {MeetingBudget.FormatUsd(budget.TotalUsd)} → {MeetingBudget.FormatUsd(newTotal)} USD · " +
                       $"剩余 {MeetingBudget.FormatUsd(newTotal - budget.SpentUsd - budget.ReservedTotal)} USD\n" +
                       "注意: 充值不改变在线状态。若成员仍处于冻结，请再调 team_rejoin_member 让它回到座位。";
            return ToolResultBuilder.Success().WithText(text).Build();
        }

        var member = team.MemberDetails.FirstOrDefault(m => string.Equals(m.AgentId, member_id, StringComparison.Ordinal));
        if (member?.Model is not { } modelRef) {
            var diag = BuildOperationFailedDiagnostic("team_top_up", $"成员 {member_id} 不存在或未挂模型（meeting_apply 装配才带模型）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
        if (modelRef.QuotaUsd is not { } quota) {
            var diag = BuildOperationFailedDiagnostic("team_top_up",
                $"成员 {member_id} 未设成员级额度（只受总池约束），无法单独充值。处置: 不传 member_id 给会议总池充值，或改 meeting.json 设 quota_usd 后重新装配。");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var newQuota = quota + amount;
        var modelResult = await _teamManager
            .SetMemberModelAsync(team_id, member_id, modelRef with { QuotaUsd = newQuota }, cancellationToken)
            .ConfigureAwait(false);
        if (!modelResult.Success) {
            var diag = BuildOperationFailedDiagnostic("team_top_up", modelResult.ErrorMessage ?? "成员额度充值失败");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var spent = budget.SpentOf(member_id);
        var text2 = $"成员 {member_id} 额度已充值 +{MeetingBudget.FormatUsd(amount)} USD\n" +
                    $"成员额度: {MeetingBudget.FormatUsd(quota)} → {MeetingBudget.FormatUsd(newQuota)} USD · " +
                    $"已花 {MeetingBudget.FormatUsd(spent)} · 可用 {MeetingBudget.FormatUsd(Math.Max(0m, newQuota - spent))} USD\n" +
                    (member.IsActive
                        ? "该成员在线，下一回合轮盘照常点名。"
                        : "该成员当前冻结，请再调 team_rejoin_member 让它重新入座（充值不会自动复会）。");
        return ToolResultBuilder.Success().WithText(text2).Build();
    }

    /// <summary>
    /// 复会：解除冻结（清离线记录 + 清连续错误 + 重新激活），可选同时加额度 — DSG061 §6.6。
    /// <para>不做自动重试：冻结是有意止损，是否回座必须由用户显式决定。</para>
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamRejoinMember, "Bring a frozen/offline member back into the room (clears offline record and error count); optionally add quota at the same time", "team")]
    public async Task<ToolResult> TeamRejoinMemberAsync(
        [McpToolParameter("Team ID")] string team_id,
        [McpToolParameter("Member agent ID")] string member_id,
        [McpToolParameter("Quota to add in USD before rejoining (optional, e.g. 5)", Required = false)] string? add_quota_usd = null,
        CancellationToken cancellationToken = default) {
        var team = await _teamManager.GetTeamAsync(team_id, cancellationToken).ConfigureAwait(false);
        if (team is null) {
            var diag = BuildOperationFailedDiagnostic("team_rejoin_member", $"团队 {team_id} 不存在（team_list 可查）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var member = team.MemberDetails.FirstOrDefault(m => string.Equals(m.AgentId, member_id, StringComparison.Ordinal));
        if (member is null) {
            var diag = BuildOperationFailedDiagnostic("team_rejoin_member",
                $"代理 {member_id} 不是团队 {team_id} 的成员。请核对成员 id（team_get 可查成员表）。");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var addQuota = 0m;
        if (!string.IsNullOrWhiteSpace(add_quota_usd)
            && (!decimal.TryParse(add_quota_usd, NumberStyles.Number, CultureInfo.InvariantCulture, out addQuota) || addQuota < 0m)) {
            var diag = BuildValidationDiagnostic("team_rejoin_member", $"add_quota_usd 非法: {add_quota_usd}（应为非负数字，如 5）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var quotaLine = string.Empty;
        if (addQuota > 0m) {
            if (member.Model is not { } modelRef) {
                var diag = BuildOperationFailedDiagnostic("team_rejoin_member",
                    $"成员 {member_id} 未挂模型，无法加额度。请用 meeting_apply 或 team_add_member 挂上模型后重试。");
                return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
            }
            var oldQuota = modelRef.QuotaUsd;
            var newQuota = (oldQuota ?? 0m) + addQuota;
            var modelResult = await _teamManager
                .SetMemberModelAsync(team_id, member_id, modelRef with { QuotaUsd = newQuota }, cancellationToken)
                .ConfigureAwait(false);
            if (!modelResult.Success) {
                var diag = BuildOperationFailedDiagnostic("team_rejoin_member", modelResult.ErrorMessage ?? "加额度失败");
                return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
            }
            quotaLine = oldQuota is { } before
                ? $"成员额度: {MeetingBudget.FormatUsd(before)} → {MeetingBudget.FormatUsd(newQuota)} USD\n"
                : $"成员额度: 未单设 → {MeetingBudget.FormatUsd(newQuota)} USD（本次起该成员受成员级额度约束）\n";
        }

        var budget = await _teamManager.GetBudgetAsync(team_id, cancellationToken).ConfigureAwait(false);
        var offlineRecord = budget.OfflineOf(member_id);
        var restored = BudgetLedger.MarkOnline(budget, member_id);
        var budgetResult = await _teamManager.UpdateBudgetAsync(team_id, restored, null, cancellationToken).ConfigureAwait(false);
        if (!budgetResult.Success) {
            var diag = BuildOperationFailedDiagnostic("team_rejoin_member", budgetResult.ErrorMessage ?? "清除离线条目失败");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var activeResult = await _teamManager.SetMemberActiveAsync(team_id, member_id, true, cancellationToken).ConfigureAwait(false);
        if (!activeResult.Success) {
            var diag = BuildOperationFailedDiagnostic("team_rejoin_member", activeResult.ErrorMessage ?? "重新激活成员失败");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        // 离线期间错过了什么：按离线时间点之后的房间消息计数（水位线不承担「已读游标」职责）。
        var missed = 0;
        if (offlineRecord is { } record) {
            var messages = await _teamManager.GetTeamMessagesAsync(team_id, 200, cancellationToken).ConfigureAwait(false);
            missed = messages.Count(m => m.Timestamp > record.AtUtc);
        }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"成员 {member_id} 已复会（重新入座）");
        sb.AppendLine(quotaLine.TrimEnd('\n'));
        if (offlineRecord is { } r0) {
            sb.AppendLine($"冻结原因: {r0.Status} · {r0.Reason}");
            sb.AppendLine($"离线期间新消息: {missed} 条（自 {r0.AtUtc.ToLocalTime():MM-dd HH:mm}）");
        } else if (member.IsActive) {
            sb.AppendLine("该成员本就在线；连续错误计数已清零。");
        } else {
            sb.AppendLine("此前无冻结记录（可能被手动停权），已重新激活。");
        }
        sb.AppendLine($"下线期间的上下文不会丢：轮盘下一轮会把最近 {MeetingTurnRunner.ContextMessageLimit} 条消息带进提示词。");
        sb.AppendLine("下一步: team_run_turn 继续开会。注意轮盘不插队——复会只是回到队列，具体这一回合轮到谁由当前游标决定。");
        return ToolResultBuilder.Success().WithText(sb.ToString().TrimEnd()).Build();
    }

    /// <summary>
    /// 改成员模型画像：换模型 / 修端点 / 改密钥变量名 / 直接设额度，不需要重建团队 — DSG061 §6.6。
    /// <para>端点写错、模型下线时用它修，避免「重建团队丢历史」。</para>
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamSetMemberModel, "Update one member's model profile (model/provider/endpoint/api_key_env/quota) without recreating the team", "team")]
    public async Task<ToolResult> TeamSetMemberModelAsync(
        [McpToolParameter("Team ID")] string team_id,
        [McpToolParameter("Member agent ID")] string member_id,
        [McpToolParameter("Model id, e.g. deepseek-chat (optional if member already has a model)", Required = false)] string? model = null,
        [McpToolParameter("Provider protocol: openai-compatible / anthropic / azure / agnes (optional)", Required = false)] string? provider = null,
        [McpToolParameter("Endpoint base URL, e.g. http://127.0.0.1:8001/v1 (optional)", Required = false)] string? endpoint = null,
        [McpToolParameter("Env var name holding the API key; empty string means no key (optional)", Required = false)] string? api_key_env = null,
        [McpToolParameter("Absolute member quota cap in USD (optional; omit to keep current)", Required = false)] string? quota_usd = null,
        CancellationToken cancellationToken = default) {
        var team = await _teamManager.GetTeamAsync(team_id, cancellationToken).ConfigureAwait(false);
        if (team is null) {
            var diag = BuildOperationFailedDiagnostic("team_set_member_model", $"团队 {team_id} 不存在（team_list 可查）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var member = team.MemberDetails.FirstOrDefault(m => string.Equals(m.AgentId, member_id, StringComparison.Ordinal));
        if (member is null) {
            var diag = BuildOperationFailedDiagnostic("team_set_member_model", $"代理 {member_id} 不是团队 {team_id} 的成员");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var current = member.Model;
        if (current is null && (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(provider))) {
            var diag = BuildValidationDiagnostic("team_set_member_model",
                $"成员 {member_id} 尚未挂模型，本次必须同时给 model 与 provider（如 deepseek-chat / openai-compatible）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var nextProvider = string.IsNullOrWhiteSpace(provider) ? current?.Provider : provider.Trim();
        if (nextProvider is null || ProtocolKindExtensions.FromValue(nextProvider) is null) {
            var diag = BuildValidationDiagnostic("team_set_member_model",
                $"未知 provider: {nextProvider}（可选: openai-compatible / anthropic / azure / agnes）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
        if (_isProtocolEnabled is not null && !_isProtocolEnabled(nextProvider)) {
            var diag = BuildValidationDiagnostic("team_set_member_model",
                $"provider '{nextProvider}' 未命中已启用的 llm-providers 节点。请改用已启用的协议，或在 profile 里启用它。");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var nextModelId = string.IsNullOrWhiteSpace(model) ? current?.ModelId : model.Trim();
        if (string.IsNullOrWhiteSpace(nextModelId)) {
            var diag = BuildValidationDiagnostic("team_set_member_model", "model 不能为空");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var nextQuota = current?.QuotaUsd;
        if (!string.IsNullOrWhiteSpace(quota_usd)) {
            if (!decimal.TryParse(quota_usd, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) || parsed < 0m) {
                var diag = BuildValidationDiagnostic("team_set_member_model", $"quota_usd 非法: {quota_usd}（应为非负数字）");
                return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
            }
            nextQuota = parsed;
        }

        var nextRef = new ModelRef {
            Provider = nextProvider,
            ModelId = nextModelId,
            Endpoint = string.IsNullOrWhiteSpace(endpoint) ? current?.Endpoint : endpoint.Trim(),
            ApiKeyEnv = api_key_env is null ? (current?.ApiKeyEnv ?? string.Empty) : api_key_env.Trim(),
            QuotaUsd = nextQuota,
        };
        var result = await _teamManager.SetMemberModelAsync(team_id, member_id, nextRef, cancellationToken).ConfigureAwait(false);
        if (!result.Success) {
            var diag = BuildOperationFailedDiagnostic("team_set_member_model", result.ErrorMessage ?? "更新成员模型失败");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var lines = new List<string> {
            $"成员 {member_id} 的模型画像已更新",
            $"  provider: {nextRef.Provider} · model: {nextRef.ModelId}",
            $"  endpoint: {(string.IsNullOrWhiteSpace(nextRef.Endpoint) ? "全局端点" : nextRef.Endpoint)}",
            $"  密钥环境变量: {(string.IsNullOrWhiteSpace(nextRef.ApiKeyEnv) ? "未设置（免密钥反代）" : nextRef.ApiKeyEnv)}",
            $"  成员额度: {(nextRef.QuotaUsd is { } q ? $"{MeetingBudget.FormatUsd(q)} USD" : "仅用总池")}",
            "改动下一回合生效；该成员的在线状态与历史记录不受影响。",
        };
        return ToolResultBuilder.Success().WithText(string.Join("\n", lines)).Build();
    }

    private static bool TryParsePresenceStatus(string? raw, out PresenceStatus status) {        switch (raw?.Trim().ToLowerInvariant()) {
            case "quota_exhausted":
            case "quota":
                status = PresenceStatus.QuotaExhausted;
                return true;
            case "too_many_errors":
            case "errors":
                status = PresenceStatus.TooManyErrors;
                return true;
            case "manual":
                status = PresenceStatus.Manual;
                return true;
            default:
                status = PresenceStatus.Active;
                return false;
        }
    }

    /// <summary>
    /// 一键装配会议：读 meeting.json → 建团队 + 挂成员模型画像 + 设发言模式 + 设会议总池 — DSG061 / ADR 0204。
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.MeetingApply, "Bootstrap a meeting from meeting.json (members, models, budget, speaking mode)", "team")]
    public async Task<ToolResult> MeetingApplyAsync(
        [McpToolParameter("Path to meeting.json (optional; falls back to JCC_MEETING_CONFIG)", Required = false)] string? config_path = null,
        CancellationToken cancellationToken = default) {
        if (_fileSystem is not { } fileSystem) {
            var diag = BuildOperationFailedDiagnostic("meeting_apply", "文件系统未注入，无法读取 meeting.json（装配层需注册 service/IFileSystem）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var loader = new MeetingConfigLoader(fileSystem);
        var load = string.IsNullOrWhiteSpace(config_path)
            ? await loader.LoadFromEnvironmentAsync(_isProtocolEnabled, cancellationToken).ConfigureAwait(false)
            : await loader.LoadAsync(config_path, _isProtocolEnabled, cancellationToken).ConfigureAwait(false);

        if (!load.Success || load.Config is not { } config) {
            var message = load.Validation.IsValid
                ? $"{load.ErrorMessage}（路径: {load.Path}）"
                : $"配置校验未通过（路径: {load.Path}）：\n{load.Validation.FormattedErrors}";
            var diag = BuildValidationDiagnostic("meeting_apply", message);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var memberIds = config.Members
            .Select(m => m.Id?.Trim())
            .OfType<string>()
            .Where(id => id.Length > 0)
            .ToList();

        if (config.MeetingName is not { } meetingName || memberIds.Count == 0) {
            var diag = BuildValidationDiagnostic("meeting_apply", "缺少会议名称或成员（校验器未拦截，属内部缺陷）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        // 开关预检必须在建团队之前：先失败，不留半配置的孤儿团队。
        var mode = TryParseSpeakingMode(config.SpeakingMode, out var parsedMode) ? parsedMode : SpeakingMode.FreeChat;
        if (mode == SpeakingMode.RoundRobin && !JccFeatureFlags.TeamRoundRobinEnabled) {
            var diag = BuildOperationFailedDiagnostic("meeting_apply", "轮盘辩论模式未启用：请设置环境变量 JCC_TEAM_ROUND_ROBIN=1，或把 speaking_mode 改为 free_chat");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        // 同名会议不能静默复用：复用会改写既有团队的历史与账本，重建又会丢历史，两条都不能替用户决定。
        var conflict = await _teamManager.GetTeamByNameAsync(meetingName.Trim(), cancellationToken).ConfigureAwait(false);
        if (conflict is not null) {
            var message =
                $"会议名 '{meetingName}' 已被团队 {conflict.TeamId} 占用（团队名唯一）。\n" +
                "处置任选其一:\n" +
                $"  · 只改额度/复会: 不用重装，用 team_top_up / team_rejoin_member 改团队 {conflict.TeamId}\n" +
                $"  · 改成员模型或端点: 用 team_set_member_model 改团队 {conflict.TeamId}\n" +
                "  · 要换一套成员/配置: 改 meeting.json 的 meeting_name 再装配（新团队，历史从零开始）\n" +
                $"  · 要清空重来: 先 team_delete {{team_id:'{conflict.TeamId}'}} 再装配（历史与账本一并删除）";
            var diag = BuildOperationFailedDiagnostic("meeting_apply", message);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var created = await _teamManager.CreateTeamAsync(
            meetingName.Trim(),
            $"meeting.json: {load.Path}",
            memberIds,
            cancellationToken).ConfigureAwait(false);
        if (!created.Success || created.Data is not { } team) {
            var errorMessage = created.ErrorMessage ?? "创建团队失败";
            var diag = BuildOperationFailedDiagnostic("meeting_apply", errorMessage);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        foreach (var member in config.Members) {
            if (member.Id is not { } memberId || member.Provider is not { } provider || member.Model is not { } modelId || member.ApiKeyEnv is not { } apiKeyEnv) {
                var diag = BuildValidationDiagnostic("meeting_apply", $"成员 {member.Id} 缺必填字段（校验器未拦截，属内部缺陷）");
                return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
            }
            var modelRef = new ModelRef {
                Provider = provider.Trim(),
                ModelId = modelId.Trim(),
                Endpoint = member.Endpoint?.Trim(),
                ApiKeyEnv = apiKeyEnv.Trim(),
                QuotaUsd = member.QuotaUsd,
            };
            var attached = await _teamManager.SetMemberModelAsync(team.TeamId, memberId.Trim(), modelRef, cancellationToken).ConfigureAwait(false);
            if (!attached.Success) {
                var diag = BuildOperationFailedDiagnostic("meeting_apply", $"成员 {memberId} 挂模型失败: {attached.ErrorMessage}");
                return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
            }
        }

        var moderator = config.Members.FirstOrDefault(m => m.Role?.Contains("moderator", StringComparison.OrdinalIgnoreCase) == true)?.Id?.Trim()
            ?? memberIds[0];
        var modeResult = await _teamManager.SetSpeakingModeAsync(team.TeamId, mode, moderator, cancellationToken).ConfigureAwait(false);
        if (!modeResult.Success) {
            var diag = BuildOperationFailedDiagnostic("meeting_apply", modeResult.ErrorMessage ?? "设置发言模式失败");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var budgetUsd = config.BudgetUsd ?? MeetingConfigValidator.DefaultBudgetUsd;
        var budget = await _teamManager.GetBudgetAsync(team.TeamId, cancellationToken).ConfigureAwait(false);
        var budgetResult = await _teamManager.UpdateBudgetAsync(
            team.TeamId, budget with { TotalUsd = budgetUsd }, null, cancellationToken).ConfigureAwait(false);
        if (!budgetResult.Success) {
            var diag = BuildOperationFailedDiagnostic("meeting_apply", budgetResult.ErrorMessage ?? "设置会议预算失败");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var lines = new List<string> {
            $"会议已装配 · {config.MeetingName}",
            $"团队: {team.TeamId}  ← 后续 team_run_turn / team_get_messages 都用这个 ID",
            $"模式: {(mode == SpeakingMode.RoundRobin ? "轮盘辩论 (round_robin)" : "自由聊天 (free_chat)")} · 主持人: {moderator}",
            $"总池: {MeetingBudget.FormatUsd(budgetUsd)} USD · 成员级额度按配置各自约束",
            $"轮转发言顺序（按此配置文件顺序）: {string.Join(" → ", memberIds)}",
            $"水位线: {config.Waterline ?? MeetingConfigValidator.DefaultWaterline}（建议 export JCC_TEAM_WATERLINE={config.Waterline ?? MeetingConfigValidator.DefaultWaterline} 保持一致）",
            "成员:",
        };
        foreach (var member in config.Members) {
            var quota = member.QuotaUsd is { } q ? $"{MeetingBudget.FormatUsd(q)} USD" : "仅用总池";
            lines.Add($"  · {member.Id} — {member.Model} @ {member.Endpoint}（额度 {quota}，密钥环境变量 {member.ApiKeyEnv}）");
        }
        lines.Add("密钥只存环境变量名，未落明文。");
        lines.Add("下一步: team_run_turn（跑一回合）→ team_get_messages（看记录）→ team_get_budget（看钱）");
        return ToolResultBuilder.Success().WithText(string.Join("\n", lines)).Build();
    }

    /// <summary>
    /// 执行一次会议回合 — 点名 → 用该成员自己的模型真实发请求 → 按实际 token 结算 → 发言落库。
    /// <para>这是 ModelRef 真正驱动 LLM 请求的入口（DSG061 A2/A3 的真实链路）。</para>
    /// </summary>
    [McpTool(TeamToolNameEnumConstants.TeamRunTurn, "Run one meeting turn: pick speaker, call that member's own model, settle cost by real tokens, post the speech", "team")]
    public async Task<ToolResult> TeamRunTurnAsync(
        [McpToolParameter("Team ID")] string team_id,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(team_id)) {
            var diag = BuildValidationDiagnostic("team_run_turn", "team_id 不能为空");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }
        if (_meetingTurnRunner is null) {
            var diag = BuildOperationFailedDiagnostic("team_run_turn",
                "查询服务工厂未注入，无法真实调用成员模型（装配层需注册 IQueryServiceFactory）。" +
                "处置: 确认 Llm 服务已注册到容器；此工具会真实发起外部模型请求并计费。");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var result = await _meetingTurnRunner.RunTurnAsync(team_id, cancellationToken).ConfigureAwait(false);
        var text = FormatMeetingTurn(result);
        if (!result.Success) {
            var diag = BuildOperationFailedDiagnostic("team_run_turn", result.Error ?? "回合失败");
            return ToolResultBuilder.Error().WithText(string.Concat(text, "\n\n", diag.FormattedMessage))
                .WithDiagnostic(diag).Build();
        }
        return ToolResultBuilder.Success().WithText(text).Build();
    }

    /// <summary>把回合结果格式化成可读回执（含模型/端点、token、花费、余额）。</summary>
    private static string FormatMeetingTurn(MeetingTurnResult result) {
        var sb = new System.Text.StringBuilder();
        var choiceLabel = result.Choice switch {
            SpeechChoice.Speak => "发言",
            SpeechChoice.Yield => "让贤",
            _ => "沉默",
        };
        sb.AppendLine($"=== 会议回合 · {result.Status} ===");
        if (result.SpeakerId is not null) sb.AppendLine($"被点名者: {result.SpeakerId}");
        if (result.ModelLabel is not null) sb.AppendLine($"使用模型: {result.ModelLabel}");
        var requestHappened = result.Status is "spoke" or "silent" or "yield";
        // 只在真的拿到模型回复时才谈「选择」；掉线/无人可点/请求失败都没有选择可言。
        if (requestHappened) sb.AppendLine($"选择: {choiceLabel}");
        if (requestHappened) {
            sb.AppendLine($"token: 输入 {result.PromptTokens} / 输出 {result.CompletionTokens}");
            sb.AppendLine($"本次花费: {MeetingBudget.FormatUsd(result.ActualCostUsd)} USD");
        }
        if (result.SpentUsd > 0m || result.RemainingUsd > 0m) {
            sb.AppendLine($"会议账单: 已花 {MeetingBudget.FormatUsd(result.SpentUsd)} / 剩余 {MeetingBudget.FormatUsd(result.RemainingUsd)} USD");
        }
        if (result.Note is not null) sb.AppendLine($"解析: {result.Note}");
        if (result.MemberWentOffline) sb.AppendLine($"⚠ 成员已掉线: {result.OfflineReason}");
        if (result.Content is not null) {
            sb.AppendLine(result.Choice == SpeechChoice.Yield ? "转交理由:" : "发言内容:");
            sb.AppendLine(result.Content);
        }
        if (result.Turn is not null) {
            sb.AppendLine($"轮次: 第 {result.Turn.Round} 轮 · 水位 {result.Turn.Waterline}/{result.Turn.WaterlineThreshold}" +
                          (result.Turn.RoundCompleted ? " · 本轮已遍历完成" : string.Empty));
        }
        return sb.ToString();
    }

    private static bool TryParseSpeakingMode(string? raw, out SpeakingMode mode) {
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

    private static bool TryParseSpeechChoice(string? raw, out SpeechChoice choice) {
        switch (raw?.Trim().ToLowerInvariant()) {
            case "speak":
            case "1":
                choice = SpeechChoice.Speak;
                return true;
            case "silent":
            case "stay_silent":
            case "2":
                choice = SpeechChoice.StaySilent;
                return true;
            case "yield":
            case "3":
                choice = SpeechChoice.Yield;
                return true;
            default:
                choice = SpeechChoice.Speak;
                return false;
        }
    }

    private static string FormatSpeakingMode(SpeakingMode mode) =>
        mode == SpeakingMode.RoundRobin ? "轮盘辩论 (round_robin)" : "自由聊天 (free_chat)";

    private static string FormatRoundTurn(RoundTurn turn) {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"=== 第 {turn.Round} 轮 · 轮盘点名 ===");
        sb.AppendLine($"被点名者: {turn.SpeakerId ?? "(无)"}");
        sb.AppendLine($"水位线: {turn.Waterline}/{turn.WaterlineThreshold} → {(turn.NeedsSpeak ? "有实质内容待回应" : "暂无迫切发言需求")}");
        if (turn.RoundCompleted) sb.AppendLine("(本轮遍历完成，下次将进入新一轮)");
        sb.AppendLine("选项:");
        foreach (var opt in turn.Options) {
            sb.AppendLine($"  {(int)opt.Choice} {opt.Label}{(opt.Recommended ? " [推荐]" : "")}");
        }
        if (turn.Context.Count > 0) {
            sb.AppendLine($"最近上下文 ({turn.Context.Count} 条):");
            foreach (var msg in turn.Context) {
                sb.AppendLine($"  [{msg.Timestamp:HH:mm:ss}] {msg.SenderId}: {msg.Content}");
            }
        }
        return sb.ToString();
    }

    #region Diagnostics

    /// <summary>
    /// 构建参数校验失败的结构化诊断
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="validationError">校验错误消息</param>
    /// <returns>结构化工具诊断</returns>
    internal static ToolDiagnostic BuildValidationDiagnostic(string toolName, string validationError) {
        return ToolDiagnostic.Create(
            reason: $"Validation failed for {toolName}",
            formattedMessage: validationError,
            details:
            [
                new("ToolName", toolName),
                new("ValidationError", validationError)
            ],
            suggestions:
            [
                "Check the input parameters and try again"
            ]);
    }

    /// <summary>
    /// 构建操作失败的结构化诊断
    /// </summary>
    /// <param name="toolName">工具名称</param>
    /// <param name="errorMessage">错误消息</param>
    /// <returns>结构化工具诊断</returns>
    internal static ToolDiagnostic BuildOperationFailedDiagnostic(string toolName, string errorMessage) {
        return ToolDiagnostic.Create(
            reason: $"{toolName} operation failed",
            formattedMessage: errorMessage,
            details:
            [
                new("ToolName", toolName),
                new("ErrorMessage", errorMessage)
            ],
            suggestions:
            [
                "Check the error message for details and try again"
            ]);
    }

    /// <summary>
    /// 构建团队不存在的结构化诊断
    /// </summary>
    /// <param name="teamId">团队 ID</param>
    /// <returns>结构化工具诊断</returns>
    internal static ToolDiagnostic BuildTeamNotFoundDiagnostic(string teamId) {
        var message = L.T(StringKey.TeamNotFound, teamId);
        return ToolDiagnostic.Create(
            reason: "Team not found",
            formattedMessage: message,
            details:
            [
                new("TeamId", teamId)
            ],
            suggestions:
            [
                "Verify the team ID is correct",
                "Use team_list to see available teams"
            ]);
    }

    #endregion

    #region Private Methods

    private void RecordTeamMetrics(string operation, string result)
        => ToolTelemetryHelper.RecordToolCount(_telemetryService, "team.handler.count", operation, result, "Team handler count");

    private static string? ValidateCommand<TCommand>(TCommand command) {
        return command switch {
            TeamCreateCommand cmd => string.IsNullOrWhiteSpace(cmd.TeamName) ? L.T(StringKey.TeamNameCannotBeEmpty) : null,
            TeamDeleteCommand cmd => string.IsNullOrWhiteSpace(cmd.TeamId) ? L.T(StringKey.TeamIdCannotBeEmpty) : null,
            TeamGetCommand cmd => string.IsNullOrWhiteSpace(cmd.TeamId) ? L.T(StringKey.TeamIdCannotBeEmpty) : null,
            TeamAddMemberCommand cmd => string.IsNullOrWhiteSpace(cmd.TeamId) ? L.T(StringKey.TeamIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.AgentId) ? L.T(StringKey.AgentIdCannotBeEmpty) : null,
            TeamRemoveMemberCommand cmd => string.IsNullOrWhiteSpace(cmd.TeamId) ? L.T(StringKey.TeamIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.AgentId) ? L.T(StringKey.AgentIdCannotBeEmpty) : null,
            TeamSendMessageCommand cmd => string.IsNullOrWhiteSpace(cmd.TeamId) ? L.T(StringKey.TeamIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.SenderId) ? L.T(StringKey.SenderIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.Content) ? L.T(StringKey.ContentCannotBeEmpty) : null,
            TeamSendDirectMessageCommand cmd => string.IsNullOrWhiteSpace(cmd.TargetAgentId) ? L.T(StringKey.TargetAgentIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.SenderId) ? L.T(StringKey.SenderIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.Content) ? L.T(StringKey.ContentCannotBeEmpty) : null,
            TeamBroadcastMessageCommand cmd => string.IsNullOrWhiteSpace(cmd.TeamId) ? L.T(StringKey.TeamIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.SenderId) ? L.T(StringKey.SenderIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.Content) ? L.T(StringKey.ContentCannotBeEmpty) : null,
            TeamGetMessagesCommand cmd => string.IsNullOrWhiteSpace(cmd.TeamId) ? L.T(StringKey.TeamIdCannotBeEmpty) : null,
            _ => null
        };
    }

    private static string FormatTeamResponse(TeamInfo team, string header) {
        var response = new System.Text.StringBuilder();
        response.AppendLine($"{header}");
        response.AppendLine($"ID: {team.TeamId}");
        response.AppendLine(L.T(StringKey.LabelTeamName, team.TeamName));

        if (!string.IsNullOrEmpty(team.Description)) {
            response.AppendLine(L.T(StringKey.LabelTeamDescription, team.Description));
        }

        response.AppendLine(L.T(StringKey.LabelMemberCount, team.Members.Count));
        if (team.Members.Count > 0) {
            response.AppendLine(L.T(StringKey.LabelMembers, string.Join(", ", team.Members)));
        }

        response.AppendLine(L.T(StringKey.TeamLabelCreatedTime, team.CreatedAt.ToString("yyyy-MM-dd HH:mm")));
        response.AppendLine(L.T(StringKey.LabelLastActivity, team.LastActivityAt.ToString("yyyy-MM-dd HH:mm")));

        return response.ToString();
    }

    private static string FormatTeamSummary(TeamInfo team) {
        var memberCount = team.Members.Count;
        return L.T(StringKey.TeamSummaryFormat, team.TeamId, team.TeamName, memberCount, team.LastActivityAt.ToString("MM-dd HH:mm"));
    }

    #endregion
}