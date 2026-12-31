namespace Core.Query;

/// <summary>
/// 审核鱼群工作流主机侧接线 — 在查询循环里把 <see cref="ReviewWorkflowSession"/> 与工具调用/收尾门禁连成闭环：
/// 提交审核鱼群即校验并记账、写文件即标记需复审、回抛同步按节点聚合、环境降级显式识别单条 verification。
/// </summary>
public sealed partial class QueryEngine {
    private RoundGateSession CreateRoundGateSession(QueryMiddlewareContext context, out bool requireRoundGate) {
        var workflow = ResolveReviewWorkflow(context);
        var session = new RoundGateSession(RoundGatePolicy.ReadStrictMode(), JccFeatureFlags.ReviewConvergenceEnabled, workflow);
        requireRoundGate = context.Options is { } options
            && (options.RequireRoundGate || session.HasActiveReviewWorkflow)
            && options.IsToolAllowed(RoundGatePolicy.ToolName);
        return session;
    }

    private ReviewWorkflowSession? ResolveReviewWorkflow(QueryMiddlewareContext context) {
        if (!ReviewWorkflowRegistry.IsWorkflowEnabled)
            return null;
        SessionId? sessionId = null;
        if (context.Options?.SessionId is { IsEmpty: false } fromOptions)
            sessionId = fromOptions;
        else if (_serviceProvider?.GetService<IChatContextManager>() is { SessionId.IsEmpty: false } manager)
            sessionId = manager.SessionId;
        return ReviewWorkflowRegistry.Get(sessionId);
    }

    /// <summary>
    /// 观测一次成功的工具结果 — 更新审核工作流并在需要时追加提示（不改原始结果语义）。
    /// </summary>
    private async Task<ToolResult> ObserveReviewToolResultAsync(
        QueryMiddlewareContext context, ToolCallRequest toolCall, ToolResult toolResult,
        RoundGateSession roundGateSession, CancellationToken cancellationToken) {
        if (roundGateSession.Workflow is not { IsStopped: false } workflow)
            return toolResult;

        var toolName = toolCall.ToolName;
        if (toolName == ToolName.Parse(SystemToolNameEnumConstants.SwarmSpawn))
            return await HandleReviewSwarmSpawnAsync(toolCall, toolResult, workflow).ConfigureAwait(false);
        if (toolName == ToolName.Parse(SystemToolNameEnumConstants.SwarmDelete))
            return HandleReviewSwarmDelete(toolCall, toolResult, workflow);
        if (toolName == ToolName.Parse("agent")) {
            HandleSingleFallback(toolCall, workflow);
            return toolResult;
        }
        if (IsWriteToolName(toolName.Value)) {
            if (!workflow.ObserveWrite())
                return toolResult;
            _logger?.LogInformation("[ReviewFlow] mode={Mode} write-observed fish={Fish}", workflow.ModeToken, DescribeFishRuns(workflow));
            return AppendReviewNote(toolResult, $"【审核工作流】{workflow.LastStatusNote}");
        }
        if (toolName == ToolName.Parse(SystemToolNameEnumConstants.RoundGate)
            || toolName == ToolName.Parse(SystemToolNameEnumConstants.SwarmControl)
            || toolName == ToolName.Parse(SystemToolNameEnumConstants.SwarmStatus)
            || toolName == ToolName.Parse(SystemToolNameEnumConstants.SwarmWait))
            await SyncReviewWorkflowAsync(workflow, cancellationToken).ConfigureAwait(false);
        return toolResult;
    }

    private async Task<ToolResult> HandleReviewSwarmSpawnAsync(
        ToolCallRequest toolCall, ToolResult toolResult, ReviewWorkflowSession workflow) {
        var text = toolResult.GetTextContent();
        if (!TryReadToken(text, "swarm_id", out var swarmId)) {
            var missing = workflow.Reject("swarm_spawn 结果缺少 swarm_id，无法确认审核鱼群已受理");
            return AppendReviewNote(toolResult, $"【审核工作流】{missing.Reason}");
        }
        if (TryReadToken(text, "shadow", out var shadow) && string.Equals(shadow, "true", StringComparison.OrdinalIgnoreCase)) {
            var shadowReject = workflow.Reject($"影子模式（shadow=true）仅校验不运行，鱼群 {swarmId} 不算完成审核；需关闭 SwarmFormationShadow 或走显式单条降级");
            return AppendReviewNote(toolResult, $"【审核工作流】{shadowReject.Reason}");
        }

        var candidates = ReadReviewNodeCandidates(toolCall.Arguments);
        var hasBoundaryWrite = HasBoundaryWritePaths(toolCall.Arguments);
        var dispatch = workflow.ValidateAndAcceptDispatch(SwarmId.From(swarmId), candidates, hasBoundaryWrite);
        if (!dispatch.Accepted) {
            _logger?.LogWarning("[ReviewFlow] dispatch rejected swarm={SwarmId} reason={Reason}", swarmId, dispatch.Reason);
            return AppendReviewNote(toolResult, $"【审核工作流】审核鱼群被拒：{dispatch.Reason}");
        }

        _logger?.LogInformation("[ReviewFlow] mode={Mode} dispatch accepted swarm={SwarmId} fish={Fish}",
            workflow.ModeToken, swarmId, DescribeFishRuns(workflow));
        var note = $"【审核工作流】已接受审核鱼群 {swarmId}（{workflow.ModeDisplay}，第 {workflow.DispatchCount} 次派审）：" +
            "提交后结束本轮等回抛，禁止 await/poll；回抛后汇总入账 round_gate(choice=3)。";
        return AppendReviewNote(toolResult, note);
    }

    private ToolResult HandleReviewSwarmDelete(ToolCallRequest toolCall, ToolResult toolResult, ReviewWorkflowSession workflow) {
        if (workflow.PendingSwarmId is not { } pending
            || !TryReadString(toolCall.Arguments, "swarm_id", out var deletedId)
            || !string.Equals(deletedId, pending.Value, StringComparison.Ordinal)
            || !toolResult.GetTextContent().Contains("deleted=true", StringComparison.OrdinalIgnoreCase))
            return toolResult;
        workflow.Stop();
        _logger?.LogInformation("[ReviewFlow] mode={Mode} phase=Stopped reason=swarm-deleted swarm={SwarmId}", workflow.ModeToken, pending.Value);
        return AppendReviewNote(toolResult, $"【审核工作流】审核鱼群 {pending.Value} 已删除，工作流终止（Stopped）；不再派新鱼群。");
    }

    private void HandleSingleFallback(ToolCallRequest toolCall, ReviewWorkflowSession workflow) {
        if (workflow.PendingSwarmId is not null)
            return;
        if (JccFeatureFlags.SwarmFormationEnabled && !JccFeatureFlags.SwarmFormationShadowEnabled)
            return;
        if (!TryReadString(toolCall.Arguments, "subagent_type", out var subType)
            || !string.Equals(subType, "verification", StringComparison.OrdinalIgnoreCase))
            return;
        if (workflow.ObserveSingleFallback())
            _logger?.LogInformation("[ReviewFlow] mode={Mode} reviewer=single-fallback fish={Fish}", workflow.ModeToken, DescribeFishRuns(workflow));
    }

    /// <summary>
    /// 从鱼群服务同步当前待回抛审核鱼群的节点状态（replace 后按新节点 id 映射）。
    /// </summary>
    private async Task SyncReviewWorkflowAsync(ReviewWorkflowSession workflow, CancellationToken cancellationToken) {
        if (workflow.PendingSwarmId is not { } pending || workflow.IsStopped)
            return;
        var service = _serviceProvider?.GetService<ISwarmService>();
        if (service is null)
            return;
        var swarmId = pending;

        var record = await service.GetAsync(swarmId, cancellationToken).ConfigureAwait(false);
        if (record is null)
            return;
        var snapshots = record.Nodes
            .Select(n => new ReviewSwarmNodeSnapshot(n.NodeId.Value, n.ReplacedFrom, n.Attempt, MapBeeStatus(n.Status)))
            .ToList();
        if (!workflow.ObserveSwarmNodes(swarmId, snapshots))
            return;
        _logger?.LogInformation("[ReviewFlow] mode={Mode} phase={Phase} fish={Fish}",
            workflow.ModeToken, workflow.Phase, DescribeFishRuns(workflow));
    }

    private static ReviewSwarmNodeStatus MapBeeStatus(SwarmBeeState status) => status switch {
        SwarmBeeState.Completed => ReviewSwarmNodeStatus.Completed,
        SwarmBeeState.Replaced => ReviewSwarmNodeStatus.Replaced,
        SwarmBeeState.Running => ReviewSwarmNodeStatus.Running,
        SwarmBeeState.Failed or SwarmBeeState.Interrupted or SwarmBeeState.Blocked or SwarmBeeState.Stalled => ReviewSwarmNodeStatus.Failed,
        _ => ReviewSwarmNodeStatus.Pending,
    };

    private static string DescribeFishRuns(ReviewWorkflowSession workflow) {
        var runs = workflow.CurrentFishRuns;
        if (runs.Count == 0)
            return "none";
        var distinct = runs.Select(r => r.State).Distinct().ToList();
        if (distinct.Count == 1)
            return $"{distinct[0].ToString().ToLowerInvariant()}×{runs.Count}";
        return string.Join(",", runs.Select(r => $"{r.NodeId}={r.State.ToString().ToLowerInvariant()}"));
    }

    private static ToolResult AppendReviewNote(ToolResult result, string? note) {
        if (string.IsNullOrWhiteSpace(note))
            return result;
        var content = result.Content.ToList();
        content.Add(new ToolContent { Type = ToolContentType.Text, Text = note });
        return result with { Content = content };
    }

    private static bool IsWriteToolName(string toolName) => toolName is
        FileToolNameEnumConstants.FileWrite or FileToolNameEnumConstants.FileEdit or FileToolNameEnumConstants.FileEditRegex
        or FileToolNameEnumConstants.FileInsertLines or FileToolNameEnumConstants.FileDeleteLines or FileToolNameEnumConstants.FileBatchEdit
        or FileToolNameEnumConstants.FileApplyPatch or FileToolNameEnumConstants.FileMove or FileToolNameEnumConstants.FileDelete
        or FileToolNameEnumConstants.DeletePath or FileToolNameEnumConstants.FileSnipLines;

    private static List<ReviewSwarmNodeCandidate> ReadReviewNodeCandidates(IReadOnlyDictionary<string, JsonElement> arguments) {
        var candidates = new List<ReviewSwarmNodeCandidate>();
        if (!arguments.TryGetValue("nodes", out var nodesElement) || nodesElement.ValueKind != JsonValueKind.Array)
            return candidates;
        var swarmVariant = arguments.TryGetValue("variant", out var variantElement) && variantElement.ValueKind == JsonValueKind.String
            ? variantElement.GetString()
            : null;
        foreach (var node in nodesElement.EnumerateArray()) {
            var id = ReadStringProperty(node, "id") ?? string.Empty;
            var variant = ReadStringProperty(node, "variant") ?? swarmVariant ?? "code";
            candidates.Add(new ReviewSwarmNodeCandidate(
                id, variant, HasNonEmptyArrayProperty(node, "depends_on"), HasNonEmptyArrayProperty(node, "allowed_paths")));
        }
        return candidates;
    }

    private static bool HasBoundaryWritePaths(IReadOnlyDictionary<string, JsonElement> arguments) =>
        arguments.TryGetValue("boundaries", out var boundaries) && HasNonEmptyArrayProperty(boundaries, "allowed_paths");

    private static string? ReadStringProperty(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool HasNonEmptyArrayProperty(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0;

    private static bool TryReadString(IReadOnlyDictionary<string, JsonElement> arguments, string name, out string value) {
        value = string.Empty;
        if (!arguments.TryGetValue(name, out var element) || element.ValueKind != JsonValueKind.String)
            return false;
        value = element.GetString() ?? string.Empty;
        return value.Length > 0;
    }

    private static bool TryReadToken(string text, string key, out string value) {
        value = string.Empty;
        var index = text.IndexOf(key + "=", StringComparison.Ordinal);
        if (index < 0)
            return false;
        var start = index + key.Length + 1;
        var end = start;
        while (end < text.Length && !char.IsWhiteSpace(text[end]))
            end++;
        value = text[start..end];
        return value.Length > 0;
    }
}