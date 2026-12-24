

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
        var command = new TeamDeleteCommand(TeamId.From(team_id));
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
        var command = new TeamGetCommand(TeamId.From(team_id));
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
        var command = new TeamAddMemberCommand(TeamId.From(team_id), AgentId.From(agent_id));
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
        var command = new TeamRemoveMemberCommand(TeamId.From(team_id), AgentId.From(agent_id));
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
        var command = new TeamSendMessageCommand(TeamId.From(team_id), sender_id, content, message_type);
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
        var command = new TeamSendDirectMessageCommand(AgentId.From(target_agent_id), sender_id, content, message_type);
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
        var command = new TeamBroadcastMessageCommand(TeamId.From(team_id), sender_id, content, message_type);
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
        var command = new TeamGetMessagesCommand(TeamId.From(team_id), limit);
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
        var result = await _teamManager.SetSpeakingModeAsync(TeamId.From(team_id), parsed, AgentId.From(moderator_id), cancellationToken).ConfigureAwait(false);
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
        var mode = await _teamManager.GetSpeakingModeAsync(TeamId.From(team_id), cancellationToken).ConfigureAwait(false);
        var text = $"房间 {team_id} 发言模式: {FormatSpeakingMode(mode)}";
        return ToolResultBuilder.Success().WithText(text).Build();
    }

    /// <summary>推进一轮轮盘，返回被点名者上下文+水位+选项 — DSG060 / ADR 0203。</summary>
    [McpTool(TeamToolNameEnumConstants.TeamAdvanceRound, "Advance fair round-robin and get speaker context", "team")]
    public async Task<ToolResult> TeamAdvanceRoundAsync(
        [McpToolParameter("Team ID")] string team_id,
        CancellationToken cancellationToken = default) {
        var result = await _teamManager.AdvanceRoundAsync(TeamId.From(team_id), cancellationToken, JccFeatureFlags.TeamWaterline).ConfigureAwait(false);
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
        var result = await _teamManager.SubmitSpeechAsync(TeamId.From(team_id), AgentId.From(speaker_id), parsed, content, cancellationToken).ConfigureAwait(false);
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
        var budget = await _teamManager.GetBudgetAsync(TeamId.From(team_id), cancellationToken).ConfigureAwait(false);
        var team = await _teamManager.GetTeamAsync(TeamId.From(team_id), cancellationToken).ConfigureAwait(false);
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
        var team = await _teamManager.GetTeamAsync(TeamId.From(team_id), cancellationToken).ConfigureAwait(false);
        var member = team?.MemberDetails.FirstOrDefault(m => m.AgentId.Value == member_id);
        var quota = member?.Model?.QuotaUsd;
        var budget = await _teamManager.GetBudgetAsync(TeamId.From(team_id), cancellationToken).ConfigureAwait(false);
        var decision = BudgetLedger.Check(budget, AgentId.From(member_id), quota, cost);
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
        var budget = await _teamManager.GetBudgetAsync(TeamId.From(team_id), cancellationToken).ConfigureAwait(false);
        var record = new MemberOfflineRecord {
            Status = parsed,
            Reason = string.IsNullOrWhiteSpace(reason) ? $"成员被标记掉线：{parsed}" : reason,
            AtUtc = DateTime.UtcNow,
        };
        var newBudget = BudgetLedger.Cancel(budget with {
            Offline = budget.Offline.SetItem(AgentId.From(member_id), record),
        }, AgentId.From(member_id));
        var result = await _teamManager.UpdateBudgetAsync(TeamId.From(team_id), newBudget, [member_id], cancellationToken).ConfigureAwait(false);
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
            var invalidDiag = BuildValidationDiagnostic("team_top_up", $"充值金额非法: {amount_usd}（应为正数，如 5 或 0.5）");
            return ToolResultBuilder.Error().WithText(invalidDiag.FormattedMessage).WithDiagnostic(invalidDiag).Build();
        }

        var outcome = await MeetingControl
            .TopUpAsync(_teamManager, TeamId.From(team_id), amount, member_id is null ? null : AgentId.From(member_id), cancellationToken)
            .ConfigureAwait(false);
        if (outcome.Success) {
            return ToolResultBuilder.Success().WithText(string.Join("\n", outcome.Lines)).Build();
        }
        var diag = BuildOperationFailedDiagnostic("team_top_up", JoinFailure(outcome));
        return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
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
        var addQuota = 0m;
        if (!string.IsNullOrWhiteSpace(add_quota_usd)
            && (!decimal.TryParse(add_quota_usd, NumberStyles.Number, CultureInfo.InvariantCulture, out addQuota) || addQuota < 0m)) {
            var diag = BuildValidationDiagnostic("team_rejoin_member", $"add_quota_usd 非法: {add_quota_usd}（应为非负数字，如 5）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var outcome = await MeetingControl
            .RejoinAsync(_teamManager, TeamId.From(team_id), AgentId.From(member_id), addQuota, cancellationToken)
            .ConfigureAwait(false);
        if (outcome.Success) {
            return ToolResultBuilder.Success().WithText(string.Join("\n", outcome.Lines)).Build();
        }
        var failDiag = BuildOperationFailedDiagnostic("team_rejoin_member", JoinFailure(outcome));
        return ToolResultBuilder.Error().WithText(failDiag.FormattedMessage).WithDiagnostic(failDiag).Build();
    }

    private ToolResult? ValidateSetModelRequest(
        AgentId memberId, ModelRef? current,
        string? model, string? provider, string? endpoint, out string nextProvider) {
        nextProvider = current?.Provider ?? string.Empty;
        if (current is null && (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(provider))) {
            return MemberModelValidationError("team_set_member_model",
                $"成员 {memberId.Value} 尚未挂模型，本次必须同时给 model 与 provider（如 deepseek-chat / openai-compatible）");
        }
        var providerPatched = !string.IsNullOrWhiteSpace(provider);
        if (providerPatched) nextProvider = provider?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(nextProvider)) {
            return MemberModelValidationError("team_set_member_model",
                "成员没有可沿用的 provider，请显式给 provider（如 openai-compatible）");
        }
        // 只校验显式切换的协议：已有 provider 是装配时认可的，换模型不该被旧 provider 挡死。
        if (providerPatched
            && VendorKindExtensions.FromValue(nextProvider) is null
            && ProtocolKindExtensions.FromValue(nextProvider) is null) {
            return MemberModelValidationError("team_set_member_model",
                $"未知 provider: {nextProvider}（可用: deepseek/openai 等供应商，或 openai-compatible / anthropic / azure / agnes 协议）");
        }
        if (providerPatched
            && ProtocolKindExtensions.FromValue(nextProvider) is not null
            && _isProtocolEnabled is not null
            && !_isProtocolEnabled(nextProvider)) {
            return MemberModelValidationError("team_set_member_model",
                $"provider '{nextProvider}' 未命中已启用的 llm-providers 节点。请改用已启用的协议，或在 profile 里启用它。");
        }
        if (!string.IsNullOrWhiteSpace(endpoint) && !Core.Agents.Coordinator.ConnectionProfile.IsValidEndpoint(endpoint)) {
            return MemberModelValidationError("team_set_member_model",
                $"endpoint 非法: {endpoint}。请填 http(s)://host[:port]/path 形式的完整 URL，端口可任意。");
        }
        return null;
    }

    private static ToolResult MemberModelValidationError(string operation, string message) {
        var diag = BuildValidationDiagnostic(operation, message);
        return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
    }

    private static ToolResult? TryParseQuotaUpdate(
        ModelRef? current, string? quotaUsd, out decimal? nextQuota, out bool patchQuota) {
        nextQuota = current?.QuotaUsd;
        patchQuota = false;
        if (string.IsNullOrWhiteSpace(quotaUsd)) return null;
        if (!decimal.TryParse(quotaUsd, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) || parsed < 0m) {
            return MemberModelValidationError("team_set_member_model", $"quota_usd 非法: {quotaUsd}（应为非负数字）");
        }
        nextQuota = parsed;
        patchQuota = true;
        return null;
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
        var team = await _teamManager.GetTeamAsync(TeamId.From(team_id), cancellationToken).ConfigureAwait(false);
        if (team is null) {
            var diag = BuildOperationFailedDiagnostic("team_set_member_model", $"团队 {team_id} 不存在（team_list 可查）");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var member = team.MemberDetails.FirstOrDefault(m => string.Equals(m.AgentId.Value, member_id, StringComparison.Ordinal));
        if (member is null) {
            var diag = BuildOperationFailedDiagnostic("team_set_member_model", $"代理 {member_id} 不是团队 {team_id} 的成员");
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var current = member.Model;
        var validationError = ValidateSetModelRequest(
            AgentId.From(member_id), current, model, provider, endpoint, out _);
        if (validationError is not null) return validationError;

        var nextModelId = string.IsNullOrWhiteSpace(model) ? current?.ModelId : model.Trim();
        if (string.IsNullOrWhiteSpace(nextModelId)) {
            return MemberModelValidationError("team_set_member_model", "model 不能为空");
        }

        var quotaError = TryParseQuotaUpdate(current, quota_usd, out var nextQuota, out var patchQuota);
        if (quotaError is not null) return quotaError;

        var outcome = await MeetingControl.SetModelAsync(
            _teamManager,
            TeamId.From(team_id),
            AgentId.From(member_id),
            new MemberModelPatch {
                ModelId = model,
                Provider = provider,
                Endpoint = endpoint,
                ApiKeyEnv = api_key_env,
                PatchApiKeyEnv = api_key_env is not null,
                QuotaUsd = nextQuota,
                PatchQuota = patchQuota,
            },
            _isProtocolEnabled,
            cancellationToken).ConfigureAwait(false);

        if (outcome.Success) {
            return ToolResultBuilder.Success().WithText(string.Join("\n", outcome.Lines)).Build();
        }
        var failDiag = BuildOperationFailedDiagnostic("team_set_member_model", JoinFailure(outcome));
        return ToolResultBuilder.Error().WithText(failDiag.FormattedMessage).WithDiagnostic(failDiag).Build();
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

        // 装配逻辑下沉到 MeetingAssembler（命令层 /room new 与工具层共用一份，避免两套实现漂移）。
        var assembled = await MeetingAssembler.AssembleAsync(
            _teamManager, config, $"meeting.json: {load.Path}", cancellationToken).ConfigureAwait(false);

        if (!assembled.Success) {
            var message = assembled.Hints.Count == 0
                ? assembled.Error ?? "装配失败"
                : $"{assembled.Error}\n处置任选其一:\n" + string.Join("\n", assembled.Hints.Select(h => $"  · {h}"));
            var diag = BuildOperationFailedDiagnostic("meeting_apply", message);
            return ToolResultBuilder.Error().WithText(diag.FormattedMessage).WithDiagnostic(diag).Build();
        }

        var lines = new List<string>(assembled.Lines) {
            "下一步: team_run_turn（跑一回合）→ team_get_messages（看记录）→ team_get_budget（看钱）",
        };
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

        var result = await _meetingTurnRunner.RunTurnAsync(TeamId.From(team_id), cancellationToken).ConfigureAwait(false);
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
        sb.AppendLine($"被点名者: {turn.SpeakerId?.Value ?? "(无)"}");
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
    /// 把领域动作失败结果拼成一段可读错误（错误原因 + 处置建议），供工具层诊断使用。
    /// </summary>
    /// <param name="outcome">领域动作结果。</param>
    /// <returns>错误文本。</returns>
    internal static string JoinFailure(MeetingActionResult outcome) {
        if (outcome.Lines.Count == 0) {
            return outcome.Error ?? "操作失败";
        }
        return $"{outcome.Error}\n处置:\n" + string.Join("\n", outcome.Lines.Select(hint => $"  · {hint}"));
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
    internal static ToolDiagnostic BuildTeamNotFoundDiagnostic(TeamId teamId) {
        var message = L.T(StringKey.TeamNotFound, teamId);
        return ToolDiagnostic.Create(
            reason: "Team not found",
            formattedMessage: message,
            details:
            [
                new("TeamId", teamId.Value)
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
            TeamDeleteCommand cmd => cmd.TeamId.IsEmpty ? L.T(StringKey.TeamIdCannotBeEmpty) : null,
            TeamGetCommand cmd => cmd.TeamId.IsEmpty ? L.T(StringKey.TeamIdCannotBeEmpty) : null,
            TeamAddMemberCommand cmd => cmd.TeamId.IsEmpty ? L.T(StringKey.TeamIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.AgentId.Value) ? L.T(StringKey.AgentIdCannotBeEmpty) : null,
            TeamRemoveMemberCommand cmd => cmd.TeamId.IsEmpty ? L.T(StringKey.TeamIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.AgentId.Value) ? L.T(StringKey.AgentIdCannotBeEmpty) : null,
            TeamSendMessageCommand cmd => cmd.TeamId.IsEmpty ? L.T(StringKey.TeamIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.SenderId) ? L.T(StringKey.SenderIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.Content) ? L.T(StringKey.ContentCannotBeEmpty) : null,
            TeamSendDirectMessageCommand cmd => cmd.TargetAgentId.IsEmpty ? L.T(StringKey.TargetAgentIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.SenderId) ? L.T(StringKey.SenderIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.Content) ? L.T(StringKey.ContentCannotBeEmpty) : null,
            TeamBroadcastMessageCommand cmd => cmd.TeamId.IsEmpty ? L.T(StringKey.TeamIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.SenderId) ? L.T(StringKey.SenderIdCannotBeEmpty)
                : string.IsNullOrWhiteSpace(cmd.Content) ? L.T(StringKey.ContentCannotBeEmpty) : null,
            TeamGetMessagesCommand cmd => cmd.TeamId.IsEmpty ? L.T(StringKey.TeamIdCannotBeEmpty) : null,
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