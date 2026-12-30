namespace Tools.Handlers;

/// <summary>
/// AgentToolHandlers 消息通信职责 — 发送消息、广播、转发用户输入。
/// 从 AgentToolHandlers.cs 拆分而来（单一职责：Messaging）。
/// </summary>
public sealed partial class AgentToolHandlers {

    /// <summary>
    /// 向运行中的代理发送消息 — 对齐 TS SendMessageTool
    /// 支持: 按名称/ID发送、广播(to="*")、结构化消息(shutdown_request/plan_approval_response)
    /// </summary>
    [McpTool(AgentToolNameEnumConstants.AgentSendMessage, "Send a message to another agent", AgentToolNameEnumConstants.Agent)]
    public async Task<ToolResult> SendMessageAsync(
        [McpToolParameter("Recipient: teammate name, agent ID, or '*' for broadcast")] string to,
        [McpToolParameter("Message content (plain text or structured JSON)")] string message,
        [McpToolParameter("5-10 word summary preview (required for plain text messages)", Required = false)] string? summary = null,
        CancellationToken cancellationToken = default) {
        if (ValidateSendInputs(to, message) is { } inputError) return inputError;
        try {
            var isStructured = StructuredMessageParser.TryParse(message, out var structuredData);
            if (ValidateMessagePayload(to, message, summary, isStructured, structuredData) is { } payloadError) return payloadError;
            if (to == "*") return await HandleBroadcastAsync(message, summary, cancellationToken).ConfigureAwait(false);
            var sent = isStructured && structuredData is not null
                ? await _agentService.SendStructuredMessageAsync(AgentId.From(to), structuredData, message, cancellationToken).ConfigureAwait(false)
                : await _agentService.SendMessageToAgentAsync(AgentId.From(to), message, cancellationToken).ConfigureAwait(false);
            if (!sent) return await HandleSendFailureAsync(to, message, summary).ConfigureAwait(false);
            ToolTelemetryHelper.RecordToolCount(_telemetryService, "agent.handler.count", "send_message", true);
            if (isStructured && structuredData is not null) return BuildStructuredSendResponse(to, structuredData);
            return ToolResultBuilder.Success().WithText(BuildSentText(to, summary)).Build();
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogError(ex, "Failed to send message to {Recipient}", to);
            return ToolResultBuilder.Error().WithText($"Failed to send message: {ex.Message}").Build();
        }
    }

    private static ToolResult? ValidateSendInputs(string to, string message) {
        if (string.IsNullOrWhiteSpace(to)) {
            var recipientDiag = AgentDiagnostics.BuildRecipientEmptyDiagnostic();
            return ToolResultBuilder.Error().WithText(recipientDiag.FormattedMessage).WithDiagnostic(recipientDiag).Build();
        }
        if (string.IsNullOrWhiteSpace(message)) {
            var msgDiag = AgentDiagnostics.BuildMessageEmptyDiagnostic();
            return ToolResultBuilder.Error().WithText(msgDiag.FormattedMessage).WithDiagnostic(msgDiag).Build();
        }
        return null;
    }

    private ToolResult? ValidateMessagePayload(string to, string message, string? summary, bool isStructured, StructuredMessageData? structuredData) {
        if (isStructured && structuredData is not null) {
            if (to == "*") {
                var broadcastDiag = AgentDiagnostics.BuildBroadcastStructuredMessageDiagnostic(structuredData.Type.ToValue());
                return ToolResultBuilder.Error().WithText(broadcastDiag.FormattedMessage).WithDiagnostic(broadcastDiag).Build();
            }
            if (structuredData.Type is TeammateMessageType.ShutdownApproved or TeammateMessageType.ShutdownRejected)
                _logger?.LogDebug("Shutdown response sent to {Recipient}", to);
        } else if (string.IsNullOrEmpty(summary)) {
            _logger?.LogWarning("Agent message sent without summary");
        }
        return null;
    }

    private async Task<ToolResult> HandleSendFailureAsync(string to, string message, string? summary) {
        var dryState = await TryLoadDryRunStateAsync(AgentId.From(to)).ConfigureAwait(false);
        if (dryState is not null) {
            await AppendDryRunMessageAsync(AgentId.From(to), message, summary).ConfigureAwait(false);
            return ToolResultBuilder.Success().WithText(BuildSentText(to, summary)).Build();
        }
        ToolTelemetryHelper.RecordToolCount(_telemetryService, "agent.handler.count", "send_message", false);
        var sendDiag = AgentDiagnostics.BuildSendMessageFailedDiagnostic(to);
        return ToolResultBuilder.Error().WithText(sendDiag.FormattedMessage).WithDiagnostic(sendDiag).Build();
    }

    private static string BuildSentText(string to, string? summary) => summary is not null ? $"Message sent to {to}: {summary}" : $"Message sent to {to}";

    private static ToolResult BuildStructuredSendResponse(string to, StructuredMessageData structuredData) {
        var typeStr = structuredData.Type.ToValue();
        return structuredData.Type switch {
            TeammateMessageType.ShutdownRequest => ToolResultBuilder.Success().WithText($"Shutdown request sent to {to} (request_id: {structuredData.RequestId})").Build(),
            TeammateMessageType.ShutdownApproved => ToolResultBuilder.Success().WithText($"Shutdown approval sent to {to} (request_id: {structuredData.RequestId})").Build(),
            TeammateMessageType.ShutdownRejected => ToolResultBuilder.Success().WithText($"Shutdown rejection sent to {to} (request_id: {structuredData.RequestId})").Build(),
            TeammateMessageType.PlanApprovalRequest => ToolResultBuilder.Success().WithText($"Plan approval request sent to {to}").Build(),
            TeammateMessageType.PlanApprovalResponse when structuredData.Approve == true => ToolResultBuilder.Success().WithText($"Plan approved for {to} (request_id: {structuredData.RequestId})").Build(),
            TeammateMessageType.PlanApprovalResponse => ToolResultBuilder.Success().WithText($"Plan rejected for {to} (request_id: {structuredData.RequestId}){(!string.IsNullOrEmpty(structuredData.Feedback) ? $": {structuredData.Feedback}" : "")}").Build(),
            _ => ToolResultBuilder.Success().WithText($"Structured message ({typeStr}) sent to {to}").Build()
        };
    }

    /// <summary>
    /// 处理广播消息 — 对齐 TS SendMessageTool handleBroadcast
    /// </summary>
    private async Task<ToolResult> HandleBroadcastAsync(string message, string? summary, CancellationToken cancellationToken) {
        // 通过 TeamManager 广播
        var teamManager = _teamManager ?? _serviceProvider?.GetService(typeof(ITeamManager)) as ITeamManager;
        if (teamManager is null) {
            var svcDiag = AgentDiagnostics.BuildBroadcastServiceUnavailableDiagnostic();
            return ToolResultBuilder.Error()
                .WithText(svcDiag.FormattedMessage)
                .WithDiagnostic(svcDiag)
                .Build();
        }

        var teams = await teamManager.ListTeamsAsync(cancellationToken).ConfigureAwait(false);
        if (teams.Count == 0) {
            var noTeamsDiag = AgentDiagnostics.BuildBroadcastNoTeamsDiagnostic();
            return ToolResultBuilder.Error()
                .WithText(noTeamsDiag.FormattedMessage)
                .WithDiagnostic(noTeamsDiag)
                .Build();
        }

        var currentAgentId = _subAgentContextAccessor.Current?.AgentId ?? AgentId.From("unknown");
        var sentCount = 0;

        foreach (var team in teams) {
            var result = await teamManager.BroadcastMessageAsync(
                team.TeamId, currentAgentId, message, null, cancellationToken).ConfigureAwait(false);
            if (result.Success) sentCount++;
        }

        ToolTelemetryHelper.RecordToolCount(_telemetryService, "agent.handler.count", "broadcast", sentCount > 0);
        return ToolResultBuilder.Success()
            .WithText($"Broadcast sent to {sentCount} team(s){(summary is not null ? $": {summary}" : "")}")
            .Build();
    }

    /// <summary>
    /// 将用户输入转发给运行中的子代理 — 主代理 LLM 协同决策时调用
    /// 用户在子代理运行期间追加的输入，通过 IAgentInputForwardQueue 入队，子代理每轮 LLM 调用前主动消费
    /// </summary>
    [McpTool(AgentToolNameEnumConstants.ForwardUserInput, "Forward user input to a running sub-agent", AgentToolNameEnumConstants.Agent)]
    public async Task<ToolResult> ForwardUserInputAsync(
        [McpToolParameter("Target sub-agent ID")] string agentId,
        [McpToolParameter("User input to forward")] string userInput,
        CancellationToken cancellationToken = default) {
        var targetAgentId = AgentId.From(agentId);
        if (targetAgentId.IsEmpty) {
            return ToolResultBuilder.Error()
                .WithText("agentId 不能为空")
                .Build();
        }

        if (string.IsNullOrWhiteSpace(userInput)) {
            return ToolResultBuilder.Error()
                .WithText("userInput 不能为空")
                .Build();
        }

        try {
            var dryState = await TryLoadDryRunStateAsync(targetAgentId).ConfigureAwait(false);
            if (dryState is not null) {
                await AppendDryRunMessageAsync(targetAgentId, userInput, "forwarded_user_input").ConfigureAwait(false);
                return ToolResultBuilder.Success()
                    .WithText($"用户输入已转发给子代理 {agentId}")
                    .Build();
            }

            var sent = await _agentService.ForwardUserInputToAgentAsync(targetAgentId, userInput, cancellationToken).ConfigureAwait(false);

            if (!sent) {
                ToolTelemetryHelper.RecordToolCount(_telemetryService, "agent.handler.count", "forward_user_input", false);
                return ToolResultBuilder.Error()
                    .WithText($"转发失败：子代理 {agentId} 不存在或转发队列未注册")
                    .Build();
            }

            ToolTelemetryHelper.RecordToolCount(_telemetryService, "agent.handler.count", "forward_user_input", true);
            return ToolResultBuilder.Success()
                .WithText($"用户输入已转发给子代理 {agentId}")
                .Build();
        } catch (Exception ex) {
            _logger?.LogError(ex, "ForwardUserInput failed for agent {AgentId}", agentId);
            return ToolResultBuilder.Error()
                .WithText($"转发异常: {ex.Message}")
                .Build();
        }
    }
}
