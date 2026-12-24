
namespace McpToolDispatch;

/// <summary>
/// 目标工具处理器 — 模型可通过 MCP 工具查询和更新目标状态
/// </summary>
[McpToolDispatch(ToolCategory.Goal)]
public sealed class GoalToolHandlers {
    private readonly IGoalEngine _goalEngine;

    /// <summary>
    /// 初始化目标工具处理器
    /// </summary>
    /// <param name="goalEngine">目标引擎</param>
    public GoalToolHandlers(IGoalEngine goalEngine) {
        _goalEngine = goalEngine ?? throw new ArgumentNullException(nameof(goalEngine));
    }

    /// <summary>
    /// 获取当前目标状态 — 模型可调用此工具查询正在执行的目标信息
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具执行结果</returns>
    [McpTool(SystemToolNameEnumConstants.GoalGet, "Get the current goal status including objective, progress, and evaluation results. Returns null if no goal is active.", "goal")]
    public Task<ToolResult> GetGoalAsync(
        CancellationToken cancellationToken = default) {
        var state = _goalEngine.CurrentState;

        if (state == null) {
            return Task.FromResult(ToolResultBuilder.Success()
                .WithText("No active goal")
                .Build());
        }

        var response = new StringBuilder();
        response.AppendLine($"Goal: {state.Objective}");
        if (!string.IsNullOrWhiteSpace(state.Verification))
            response.AppendLine($"Verification: {state.Verification}");
        if (state.Mode == GoalMode.Swarm)
            response.AppendLine("Mode: swarm");
        response.AppendLine($"Status: {state.Status}");
        response.AppendLine($"Turns: {state.TurnsCompleted}");
        response.AppendLine($"Tokens: {state.TokensUsed}{(state.TokenBudget.HasValue ? $"/{state.TokenBudget.Value}" : "")}");
        response.AppendLine($"Elapsed: {(int)state.Elapsed.TotalSeconds}s");

        if (state.Mode == GoalMode.Swarm) {
            if (state.SwarmNodes.Count == 0) {
                response.AppendLine("Swarm nodes: planning...");
            } else {
                var completed = state.SwarmNodes.Count(n => n.Status == GoalNodeStatus.Completed);
                response.AppendLine($"Swarm nodes: {completed}/{state.SwarmNodes.Count} completed (use #index, NodeId, or 'N号' as selectors in swarm_control)");
                for (var i = 0; i < state.SwarmNodes.Count; i++) {
                    var node = state.SwarmNodes[i];
                    var deps = node.DependsOn.Count > 0 ? $" <- {string.Join(",", node.DependsOn)}" : string.Empty;
                    var blocked = node.IsBlocked ? " [BLOCKED]" : string.Empty;
                    var reason = string.IsNullOrWhiteSpace(node.StopReason) ? string.Empty : $" reason={node.StopReason}";
                    response.AppendLine($"- #{i + 1} [{node.Status.ToValue()}]{blocked} {node.NodeId} — {node.Title}{deps} | agent={node.AgentId?.Value ?? "-"} | turns={node.TurnsCompleted} | snapshot={node.ConversationSnapshot.Count}{reason}");
                }
            }
        }

        if (state.Constraints.Count > 0) {
            response.AppendLine($"Constraints: {string.Join("; ", state.Constraints)}");
        }

        if (state.LastEvaluation != null) {
            response.AppendLine($"Last evaluation: {(state.LastEvaluation.IsCompleted ? "COMPLETED" : "NOT COMPLETED")} — {state.LastEvaluation.Reason}");
        }

        return Task.FromResult(ToolResultBuilder.Success()
            .WithText(response.ToString())
            .Build());
    }

    /// <summary>
    /// 控制蜂群子代理 — 支持查看状态、停止、重启、屏蔽与解除屏蔽单个或一组子代理。
    /// </summary>
    [McpTool(SystemToolNameEnumConstants.SwarmControl, "Control GoalSwarm subagents (goal_swarm). Actions: status/stop/restart/block/unblock. Select nodes via node_ids (accepts NodeId, '#1', '1号'), or all=true with optional except=[...]. Restart preserves each subagent's thinking snapshot and resumes the swarm loop. For user requests like 'stop the swarm, restart all except #2 because #2 went off track': call restart with all=true and except=['2号'], then block node_ids=['2号'] with reason. Never invent node numbers; check goal_get first.", "goal")]
    public async Task<ToolResult> ControlSwarmAsync(
        [McpToolParameter("Control action", Required = true, EnumValues = new[] { "status", "stop", "restart", "block", "unblock" })] string action,
        [McpToolParameter("Node selectors: NodeId, '#1', '1号', or title", Required = false)] string[]? node_ids = null,
        [McpToolParameter("Select all subagents", Required = false)] bool all = false,
        [McpToolParameter("Node selectors to exclude from selection", Required = false)] string[]? except = null,
        [McpToolParameter("Reason for stop/restart/block", Required = false)] string? reason = null,
        CancellationToken cancellationToken = default) {
        var result = await _goalEngine.ControlSwarmAsync(new SwarmControlRequest {
            Action = action,
            NodeIds = node_ids?.ToList() ?? [],
            All = all,
            Except = except?.ToList() ?? [],
            Reason = reason,
        }, cancellationToken).ConfigureAwait(false);

        return result.Success
            ? ToolResultBuilder.Success().WithText(result.Message).Build()
            : ToolResultBuilder.Error().WithText(result.Message).Build();
    }

    /// <summary>
    /// 更新目标状态 — 模型可标记目标为已完成或无法完成
    /// 仅允许 achieved/unmet，通过引擎方法安全更新（线程安全）
    /// </summary>
    /// <param name="status">目标新状态，必须为 achieved 或 unmet</param>
    /// <param name="reason">状态变更原因</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具执行结果</returns>
    [McpTool(SystemToolNameEnumConstants.GoalUpdate, "Update the current goal status. The model can mark a goal as achieved or unmet. Only 'achieved' and 'unmet' statuses are allowed via this tool.", "goal")]
    public async Task<ToolResult> UpdateGoalAsync(
        [McpToolParameter("New status for the goal. Must be 'achieved' or 'unmet'.", Required = true, EnumValues = new[] { GoalStatusEnumConstants.Achieved, GoalStatusEnumConstants.Unmet })] string status,
        [McpToolParameter("Reason for the status change", Required = true)] string reason,
        CancellationToken cancellationToken = default) {
        if (_goalEngine.CurrentState == null) {
            return ToolResultBuilder.Error()
                .WithText("No active goal to update")
                .Build();
        }

        if (string.IsNullOrWhiteSpace(status)) {
            return ToolResultBuilder.Error()
                .WithText("status is required. Must be 'achieved' or 'unmet'")
                .Build();
        }

        if (string.IsNullOrWhiteSpace(reason)) {
            return ToolResultBuilder.Error()
                .WithText("reason is required")
                .Build();
        }

        var objective = _goalEngine.CurrentState.Objective;

        var goalStatus = GoalStatusExtensions.FromValue(status) ?? throw new ArgumentException($"Invalid goal status: {status}");

        switch (goalStatus) {
            case GoalStatus.Achieved:
            await _goalEngine.MarkCompletedAsync(reason, cancellationToken).ConfigureAwait(false);
            break;

            case GoalStatus.Unmet:
            await _goalEngine.MarkUnmetAsync(reason, cancellationToken).ConfigureAwait(false);
            break;

            default:
            return ToolResultBuilder.Error()
                .WithText($"Invalid status: '{status}'. Must be 'achieved' or 'unmet'")
                .Build();
        }

        var finalStatus = _goalEngine.CurrentState?.Status.ToString() ?? status;
        return ToolResultBuilder.Success()
            .WithText($"Goal updated: {objective} → {finalStatus} ({reason})")
            .Build();
    }
}