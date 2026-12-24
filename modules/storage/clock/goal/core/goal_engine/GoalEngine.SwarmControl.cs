namespace Core.Goal;

public sealed partial class GoalEngine {
    private async Task HandleStopSwarmAsync(StopSwarmCmd cmd) {
        var state = _run.State;
        if (state is null || state.Mode != GoalMode.Swarm)
            return;

        MarkSwarmNodesStopped(state, cmd.Reason ?? "蜂群已停止");
        CancelAllSwarmNodeOperations();
        if (state.Status == GoalStatus.Pursuing)
            await PauseSwarmGoalAsync(state, cmd.CancellationToken).ConfigureAwait(false);
        await PersistStateAsync(cmd.CancellationToken).ConfigureAwait(false);
    }

    private async Task PauseSwarmGoalAsync(GoalState state, CancellationToken ct) {
        if (state.Status != GoalStatus.Pursuing)
            return;
        if (_deps.LifecyclePipeline is not null)
            await PauseViaPipelineAsync(ct).ConfigureAwait(false);
        else
            await PauseDirectAsync(ct).ConfigureAwait(false);
    }

    private void MarkSwarmNodesStopped(GoalState? state, string reason) {
        if (state is not { Mode: GoalMode.Swarm })
            return;
        foreach (var node in state.SwarmNodes) {
            if (node.Status is GoalNodeStatus.Pending or GoalNodeStatus.Running or GoalNodeStatus.Communicating) {
                node.Status = GoalNodeStatus.Stopped;
                node.StopReason = reason;
            }
        }
    }

    private static void PrepareSwarmForResume(GoalState? state) {
        if (state is not { Mode: GoalMode.Swarm })
            return;
        foreach (var node in state.SwarmNodes) {
            if (!node.IsBlocked && node.Status is GoalNodeStatus.Stopped or GoalNodeStatus.Running or GoalNodeStatus.Communicating) {
                node.Status = GoalNodeStatus.Pending;
                node.StopReason = null;
            }
        }
    }

    private void CancelAllSwarmNodeOperations() {
        foreach (var cts in _run.SwarmNodeCancels.Values)
            TryCancelSwarmNodeCts(cts);
    }

    private void CancelSwarmNodeOperation(string nodeId) {
        if (!_run.SwarmNodeCancels.TryRemove(nodeId, out var cts))
            return;
        TryCancelSwarmNodeCts(cts);
    }

    private void TryCancelSwarmNodeCts(CancellationTokenSource cts) {
        try {
            cts.Cancel();
        } catch (ObjectDisposedException ex) {
            _deps.Logger?.LogDebug(ex, "[GoalEngine] 子代理取消源已释放，忽略本次取消");
        }
    }

    private async Task<SwarmControlResult> HandleSwarmControlAsync(SwarmControlRequest request, CancellationToken ct) {
        var state = _run.State;
        if (state is null)
            return SwarmControlResult.Fail("当前没有目标，无法控制蜂群。");
        if (state.Mode != GoalMode.Swarm)
            return SwarmControlResult.Fail("当前目标不是蜂群模式，无法控制蜂群子代理。");

        var action = request.Action.Trim().ToLowerInvariant();
        if (action is not ("status" or "stop" or "restart" or "block" or "unblock"))
            return SwarmControlResult.Fail("未知动作，支持 status/stop/restart/block/unblock。");

        if (action == "status")
            return BuildSwarmStatusResult(state, request);

        if (!TryResolveSelection(state, request, out var selected, out var error))
            return SwarmControlResult.Fail(error ?? "无法识别子代理选择器。");
        if (selected.Count == 0)
            return SwarmControlResult.Fail($"没有匹配的子代理。{FormatNodeCatalog(state)}");

        return action switch {
            "stop" => await ControlStopSelectedAsync(state, selected, request, ct).ConfigureAwait(false),
            "block" => await ControlBlockSelectedAsync(state, selected, request, ct).ConfigureAwait(false),
            "unblock" or "restart" => await ControlRestartSelectedAsync(state, selected, request, ct).ConfigureAwait(false),
            _ => SwarmControlResult.Fail("未知动作。"),
        };
    }

    private SwarmControlResult BuildSwarmStatusResult(GoalState state, SwarmControlRequest request) {
        if (!TryResolveSelectionForStatus(state, request, out var selected, out var error))
            return SwarmControlResult.Fail(error ?? "无法识别子代理选择器。");
        return SwarmControlResult.Ok(FormatSwarmStatusReport(state, selected));
    }

    private async Task<SwarmControlResult> ControlStopSelectedAsync(
        GoalState state,
        List<SwarmNodeState> selected,
        SwarmControlRequest request,
        CancellationToken ct) {
        var stopWholeSwarm = request.All && request.Except.Count == 0 && state.Status == GoalStatus.Pursuing;
        if (stopWholeSwarm) {
            MarkSwarmNodesStopped(state, request.Reason ?? "主代理停止蜂群");
            CancelAllSwarmNodeOperations();
            await PauseSwarmGoalAsync(state, ct).ConfigureAwait(false);
            await PersistStateAsync(ct).ConfigureAwait(false);
            return SwarmControlResult.Ok("已停止整个蜂群（目标已暂停，各子代理思考快照已保留，可 restart 继续）。", AffectedLabels(state, state.SwarmNodes));
        }

        var affected = new List<string>();
        var skipped = new List<string>();
        foreach (var node in selected) {
            if (node.Status == GoalNodeStatus.Completed) {
                skipped.Add(LabelOf(state, node));
                continue;
            }
            node.Status = GoalNodeStatus.Stopped;
            node.StopReason = request.Reason ?? "主代理停止";
            CancelSwarmNodeOperation(node.NodeId);
            affected.Add(LabelOf(state, node));
        }
        await PersistStateAsync(ct).ConfigureAwait(false);
        return SwarmControlResult.Ok(
            $"已停止 {affected.Count} 个子代理: {JoinOrNone(affected)}{FormatSkipped(skipped)}", affected);
    }

    private async Task<SwarmControlResult> ControlBlockSelectedAsync(
        GoalState state,
        List<SwarmNodeState> selected,
        SwarmControlRequest request,
        CancellationToken ct) {
        var affected = new List<string>();
        foreach (var node in selected) {
            node.IsBlocked = true;
            node.StopReason = request.Reason ?? "主代理屏蔽";
            if (node.Status != GoalNodeStatus.Completed) {
                node.Status = GoalNodeStatus.Stopped;
                CancelSwarmNodeOperation(node.NodeId);
            }
            affected.Add(LabelOf(state, node));
        }
        await PersistStateAsync(ct).ConfigureAwait(false);
        return SwarmControlResult.Ok(
            $"已屏蔽 {affected.Count} 个子代理（不参与调度与重启，快照保留）: {JoinOrNone(affected)}", affected);
    }

    private async Task<SwarmControlResult> ControlRestartSelectedAsync(
        GoalState state,
        List<SwarmNodeState> selected,
        SwarmControlRequest request,
        CancellationToken ct) {
        var affected = new List<string>();
        var skipped = new List<string>();
        foreach (var node in selected) {
            node.IsBlocked = false;
            if (node.Status == GoalNodeStatus.Completed) {
                skipped.Add(LabelOf(state, node));
                continue;
            }
            CancelSwarmNodeOperation(node.NodeId);
            node.Status = GoalNodeStatus.Pending;
            node.Error = null;
            node.StopReason = null;
            affected.Add(LabelOf(state, node));
        }

        if (affected.Count == 0) {
            await PersistStateAsync(ct).ConfigureAwait(false);
            return SwarmControlResult.Ok($"没有可重启的子代理（已完成节点保持不变）{FormatSkipped(skipped)}");
        }

        await EnsureSwarmLoopRunningAsync(state, ct).ConfigureAwait(false);
        await PersistStateAsync(ct).ConfigureAwait(false);
        return SwarmControlResult.Ok(
            $"已重新激活 {affected.Count} 个子代理（保留各自思考快照，从上次进度继续）: {JoinOrNone(affected)}{FormatSkipped(skipped)}；蜂群已恢复执行。",
            affected);
    }

    private async Task EnsureSwarmLoopRunningAsync(GoalState state, CancellationToken ct) {
        if (state.Status != GoalStatus.Pursuing) {
            GoalStateTransitions.Transit(state, GoalOperation.Resume);
            state.PausedAt = null;
            state.AchievedAt = null;
            state.LastEvaluation = null;
            await SwitchToGoalPermissionModeAsync(ct).ConfigureAwait(false);
            StartEngineLoop();
            return;
        }
        if (_run.EngineLoop is null || _run.EngineLoop.IsCompleted)
            StartEngineLoop();
    }

    private static bool TryResolveSelectionForStatus(
        GoalState state,
        SwarmControlRequest request,
        out List<SwarmNodeState> selected,
        out string? error) {
        if (!request.All && request.NodeIds.Count == 0 && request.Except.Count == 0) {
            selected = [.. state.SwarmNodes];
            error = null;
            return true;
        }
        return TryResolveSelection(state, request, out selected, out error);
    }

    private static bool TryResolveSelection(
        GoalState state,
        SwarmControlRequest request,
        out List<SwarmNodeState> selected,
        out string? error) {
        selected = [];
        error = null;
        if (!request.All && request.NodeIds.Count == 0) {
            error = $"必须指定 node_ids，或设置 all=true。{FormatNodeCatalog(state)}";
            return false;
        }

        if (request.All) {
            selected.AddRange(state.SwarmNodes);
        } else {
            if (!TryResolveTokens(state, request.NodeIds, selected, out error))
                return false;
        }

        if (request.Except.Count > 0) {
            var excluded = new List<SwarmNodeState>();
            if (!TryResolveTokens(state, request.Except, excluded, out error))
                return false;
            var excludedIds = excluded.Select(n => n.NodeId).ToHashSet(StringComparer.Ordinal);
            selected.RemoveAll(node => excludedIds.Contains(node.NodeId));
        }
        return true;
    }

    private static bool TryResolveTokens(
        GoalState state,
        IReadOnlyList<string> tokens,
        List<SwarmNodeState> resolved,
        out string? error) {
        error = null;
        var seenIds = new HashSet<string>(resolved.Select(n => n.NodeId), StringComparer.Ordinal);
        foreach (var raw in tokens) {
            if (IsAllToken(raw)) {
                foreach (var allNode in state.SwarmNodes) {
                    if (seenIds.Add(allNode.NodeId)) resolved.Add(allNode);
                }
                continue;
            }
            var node = ResolveNodeSelector(state, raw);
            if (node is null) {
                error = $"无法识别子代理选择器 '{raw}'。{FormatNodeCatalog(state)}";
                return false;
            }
            if (seenIds.Add(node.NodeId)) resolved.Add(node);
        }
        return true;
    }

    private static bool IsAllToken(string raw) {
        var token = raw.Trim();
        return token.Equals("all", StringComparison.OrdinalIgnoreCase)
            || token is "*" or "全部" or "所有" or "全体";
    }

    private static SwarmNodeState? ResolveNodeSelector(GoalState state, string raw) {
        var token = raw.Trim();
        var indexToken = token.TrimStart('#');
        if (indexToken.StartsWith('第')) indexToken = indexToken[1..];
        if (indexToken.EndsWith('号')) indexToken = indexToken[..^1];
        if (int.TryParse(indexToken, out var number) && number >= 1 && number <= state.SwarmNodes.Count)
            return state.SwarmNodes[number - 1];

        return state.SwarmNodes.FirstOrDefault(n => n.NodeId.Equals(token, StringComparison.OrdinalIgnoreCase))
            ?? state.SwarmNodes.FirstOrDefault(n => n.Title.Equals(token, StringComparison.OrdinalIgnoreCase));
    }

    private static string FormatNodeCatalog(GoalState state) {
        if (state.SwarmNodes.Count == 0)
            return "当前蜂群没有子代理。";
        var items = state.SwarmNodes.Select((node, index) => $"#{index + 1}={node.NodeId}");
        return $"可选子代理: {string.Join(", ", items)}";
    }

    private static string FormatSwarmStatusReport(GoalState state, IReadOnlyList<SwarmNodeState> nodes) {
        var lines = new List<string> {
            $"蜂群状态: {state.Status} | 节点 {nodes.Count}/{state.SwarmNodes.Count} | 总轮次 {state.TurnsCompleted} | Token {state.TokensUsed}"
        };
        var selectedIds = nodes.Select(n => n.NodeId).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < state.SwarmNodes.Count; i++) {
            var node = state.SwarmNodes[i];
            if (!selectedIds.Contains(node.NodeId))
                continue;
            var blocked = node.IsBlocked ? " [已屏蔽]" : string.Empty;
            var reason = string.IsNullOrWhiteSpace(node.StopReason) ? string.Empty : $" | 原因: {node.StopReason}";
            lines.Add($"#{i + 1} [{StatusText(node.Status)}]{blocked} {node.NodeId} — {node.Title} | agent={node.AgentId?.Value ?? "-"} | 轮次={node.TurnsCompleted} | 快照={node.ConversationSnapshot.Count}条{reason}");
        }
        return string.Join("\n", lines);
    }

    private static string StatusText(GoalNodeStatus status) => status switch {
        GoalNodeStatus.Pending => "待执行",
        GoalNodeStatus.Running => "进行中",
        GoalNodeStatus.Communicating => "沟通",
        GoalNodeStatus.Stopped => "停止",
        GoalNodeStatus.Completed => "已完成",
        GoalNodeStatus.Failed => "失败",
        GoalNodeStatus.Skipped => "跳过",
        _ => status.ToString(),
    };

    private static string LabelOf(GoalState state, SwarmNodeState node) {
        var index = state.SwarmNodes.IndexOf(node) + 1;
        return $"#{index}({node.NodeId})";
    }

    private static List<string> AffectedLabels(GoalState state, IEnumerable<SwarmNodeState> nodes) =>
        nodes.Select(node => LabelOf(state, node)).ToList();

    private static string JoinOrNone(List<string> items) => items.Count == 0 ? "（无）" : string.Join(", ", items);

    private static string FormatSkipped(List<string> skipped) =>
        skipped.Count == 0 ? string.Empty : $"；已跳过已完成节点: {string.Join(", ", skipped)}";
}