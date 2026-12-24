namespace Core.Goal;

public sealed partial class GoalEngine {
    private async Task RunSwarmLoopAsync(GoalState state, CancellationToken ct) {
        if (!FeatureFlagCatalog.GetBool(JccFeatureFlag.GoalSwarm))
            throw new InvalidOperationException("GoalSwarm 开关已关闭");

        if (state.SwarmNodes.Count == 0)
            await PlanSwarmAsync(state, ct).ConfigureAwait(false);

        foreach (var node in state.SwarmNodes) {
            if (node.Status is GoalNodeStatus.Running or GoalNodeStatus.Communicating)
                node.Status = GoalNodeStatus.Pending;
        }

        while (!ct.IsCancellationRequested) {
            if (_run.State is null || state.Status != GoalStatus.Pursuing)
                return;

            SyncSwarmTotals(state);
            if (state.TokenBudget is > 0 && state.TokensUsed >= state.TokenBudget.Value) {
                await MarkBudgetLimitedAsync().ConfigureAwait(false);
                return;
            }

            var failed = state.SwarmNodes.FirstOrDefault(n => !n.IsBlocked && n.Status == GoalNodeStatus.Failed);
            if (failed is not null) {
                await MarkUnmetAsync($"蜂群子目标失败 {failed.NodeId}: {failed.Error ?? "未知原因"}", CancellationToken.None).ConfigureAwait(false);
                return;
            }

            var ready = state.SwarmNodes
                .Where(n => !n.IsBlocked && n.Status == GoalNodeStatus.Pending && AllDependenciesCompleted(state, n))
                .ToList();

            if (ready.Count == 0) {
                if (await HandleNoReadySwarmNodesAsync(state, ct).ConfigureAwait(false))
                    return;
                continue;
            }

            var tasks = ready.Select(node => RunSwarmNodeAsync(state, node, ct)).ToList();
            await Task.WhenAll(tasks).ConfigureAwait(false);

            SyncSwarmTotals(state);
            await PersistStateAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task<bool> HandleNoReadySwarmNodesAsync(GoalState state, CancellationToken ct) {
        if (state.SwarmNodes.Any(n => !n.IsBlocked && n.Status == GoalNodeStatus.Pending)) {
            await MarkUnmetAsync("蜂群 DAG 无法继续：存在未满足依赖的子目标", CancellationToken.None).ConfigureAwait(false);
            return true;
        }

        var stopped = state.SwarmNodes.FirstOrDefault(n => !n.IsBlocked && n.Status == GoalNodeStatus.Stopped);
        if (stopped is not null) {
            await MarkUnmetAsync(
                $"蜂群子目标 {stopped.NodeId} 已停止，需通过 swarm_control 重启或屏蔽后再继续",
                CancellationToken.None).ConfigureAwait(false);
            return true;
        }

        await EvaluateAndCloseSwarmAsync(state, ct).ConfigureAwait(false);
        return true;
    }

    private static void SyncSwarmTotals(GoalState state) {
        state.TokensUsed = state.SwarmNodes.Sum(n => n.TokensUsed);
        state.TurnsCompleted = state.SwarmNodes.Sum(n => n.TurnsCompleted);
    }

    private async Task PlanSwarmAsync(GoalState state, CancellationToken ct) {
        var plan = await _deps.SwarmPlanner.PlanAsync(
            state.Objective,
            state.Verification,
            state.Constraints,
            ct).ConfigureAwait(false);

        state.SwarmNodes.Clear();
        foreach (var planned in plan.Nodes) {
            state.SwarmNodes.Add(new SwarmNodeState {
                NodeId = planned.NodeId,
                Title = planned.Title,
                Objective = planned.Objective,
                Verification = planned.Verification,
                Constraints = [.. planned.Constraints],
                DependsOn = [.. planned.DependsOn],
                Status = GoalNodeStatus.Pending,
            });
        }

        _deps.Logger?.LogInformation("[GoalEngine] 蜂群计划生成: {GoalId}, {NodeCount} 个节点", state.GoalId, state.SwarmNodes.Count);
        await PersistStateAsync(ct).ConfigureAwait(false);
    }

    private async Task RunSwarmNodeAsync(GoalState state, SwarmNodeState node, CancellationToken swarmCt) {
        var constraints = MergeConstraints(state.Constraints, node.Constraints);
        var nodeCts = RegisterSwarmNodeCts(node.NodeId, swarmCt);
        var ct = nodeCts.Token;
        try {
            while (!ct.IsCancellationRequested && !node.IsBlocked) {
                var estimatedUsed = state.SwarmNodes.Sum(n => n.TokensUsed);
                if (state.TokenBudget is > 0 && estimatedUsed >= state.TokenBudget.Value) {
                    node.Status = GoalNodeStatus.Pending;
                    return;
                }

                node.Status = GoalNodeStatus.Running;
                var roundNumber = node.TurnsCompleted + 1;
                var prompt = BuildSwarmNodeRoundPrompt(state, node, constraints, roundNumber);
                var roundOutput = await ExecuteGoalRoundAsync(
                    state, roundNumber, prompt, RemainingSwarmBudget(state, estimatedUsed), ct,
                    $"swarm-{node.NodeId}-round", [.. node.ConversationSnapshot], node.NodeId).ConfigureAwait(false);
                if (ct.IsCancellationRequested || node.IsBlocked)
                    return;

                ApplySwarmRoundOutput(node, prompt, roundNumber, roundOutput);
                node.Status = GoalNodeStatus.Communicating;

                var evaluation = await EvaluateObjectiveAsync(
                    node.Objective, node.Verification, constraints, roundOutput.Text, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || node.IsBlocked)
                    return;

                node.Evaluation = evaluation;
                if (evaluation.IsCompleted) {
                    node.Status = GoalNodeStatus.Completed;
                    node.StopReason = null;
                    _deps.Logger?.LogInformation("[GoalEngine] 蜂群子代理完成: {GoalId}/{NodeId}, 轮次 {Turns}",
                        state.GoalId, node.NodeId, node.TurnsCompleted);
                    return;
                }
            }
        } catch (OperationCanceledException) {
            if (node.Status is GoalNodeStatus.Running or GoalNodeStatus.Communicating) {
                node.Status = GoalNodeStatus.Stopped;
                node.StopReason ??= node.IsBlocked ? "子代理被屏蔽" : "子代理已停止";
            }
        } finally {
            UnregisterSwarmNodeCts(node.NodeId, nodeCts);
        }
    }

    private string BuildSwarmNodeRoundPrompt(
        GoalState state,
        SwarmNodeState node,
        List<string> constraints,
        int roundNumber) {
        var upstreamResults = BuildUpstreamResults(state, node);
        return ContinuationPromptBuilder.BuildSwarmNodePrompt(
            state.GoalId,
            state.Objective,
            node.NodeId,
            node.Title,
            node.Objective,
            node.Verification,
            constraints,
            upstreamResults,
            roundNumber,
            node.TokensUsed,
            state.TokenBudget,
            node.Evaluation);
    }

    private static int? RemainingSwarmBudget(GoalState state, int estimatedUsed) =>
        state.TokenBudget.HasValue ? Math.Max(1, state.TokenBudget.Value - estimatedUsed) : null;

    private void ApplySwarmRoundOutput(
        SwarmNodeState node,
        string prompt,
        int roundNumber,
        GoalRoundOutput output) {
        node.TurnsCompleted = roundNumber;
        node.TokensUsed += output.TokensUsed;
        node.AgentId = output.AgentId ?? node.AgentId;
        node.Output = output.Text;
        AppendSwarmSnapshot(node, prompt, output.Text);
    }

    private void AppendSwarmSnapshot(SwarmNodeState node, string prompt, string output) {
        node.ConversationSnapshot ??= [];
        node.ConversationSnapshot.Add(new ApiMessageDocument {
            Role = "user",
            Content = prompt,
        });
        node.ConversationSnapshot.Add(new ApiMessageDocument {
            Role = "assistant",
            Content = output,
        });
        node.SnapshotUpdatedAt = _deps.Clock.GetUtcNow();
    }

    private CancellationTokenSource RegisterSwarmNodeCts(NodeId nodeId, CancellationToken swarmCt) {
        var nodeCts = CancellationTokenSource.CreateLinkedTokenSource(swarmCt);
        if (_run.SwarmNodeCancels.TryGetValue(nodeId.Value, out var previous) && !ReferenceEquals(previous, nodeCts))
            TryCancelSwarmNodeCts(previous);
        _run.SwarmNodeCancels[nodeId.Value] = nodeCts;
        return nodeCts;
    }

    private void UnregisterSwarmNodeCts(NodeId nodeId, CancellationTokenSource nodeCts) {
        if (_run.SwarmNodeCancels.TryGetValue(nodeId.Value, out var current) && ReferenceEquals(current, nodeCts))
            _run.SwarmNodeCancels.TryRemove(nodeId.Value, out _);
        nodeCts.Dispose();
    }

    private async Task EvaluateAndCloseSwarmAsync(GoalState state, CancellationToken ct) {
        var summary = BuildSwarmSummary(state);
        var evaluation = await EvaluateObjectiveAsync(
            state.Objective, state.Verification, state.Constraints, summary, ct).ConfigureAwait(false);
        state.LastEvaluation = evaluation;
        await PersistStateAsync(ct).ConfigureAwait(false);

        if (evaluation.IsCompleted) {
            await MarkCompletedAsync(evaluation.Reason, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        await MarkUnmetAsync($"蜂群子目标均已执行，但整体验收未通过: {evaluation.Reason}", CancellationToken.None).ConfigureAwait(false);
    }

    private static bool AllDependenciesCompleted(GoalState state, SwarmNodeState node) {
        foreach (var dep in node.DependsOn) {
            var upstream = state.SwarmNodes.FirstOrDefault(n => n.NodeId.Value == dep);
            if (upstream is null || upstream.Status != GoalNodeStatus.Completed)
                return false;
        }
        return true;
    }

    private static List<string> MergeConstraints(List<string> globalConstraints, List<string> nodeConstraints) {
        var merged = new List<string>(globalConstraints.Count + nodeConstraints.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var constraint in globalConstraints.Concat(nodeConstraints)) {
            if (!string.IsNullOrWhiteSpace(constraint) && seen.Add(constraint))
                merged.Add(constraint);
        }
        return merged;
    }

    private static string BuildUpstreamResults(GoalState state, SwarmNodeState node) {
        if (node.DependsOn.Count == 0)
            return string.Empty;

        var parts = new List<string>(node.DependsOn.Count);
        foreach (var dep in node.DependsOn) {
            var upstream = state.SwarmNodes.FirstOrDefault(n => n.NodeId.Value == dep);
            if (upstream is null) continue;
            parts.Add($"### {upstream.NodeId} — {upstream.Title}\n{upstream.Output ?? "（无输出）"}");
        }
        return string.Join("\n\n", parts);
    }

    private static string BuildSwarmSummary(GoalState state) {
        var parts = state.SwarmNodes
            .Where(n => !n.IsBlocked)
            .Select(n => $"### Node {n.NodeId} — {n.Title}\nObjective:\n{n.Objective}\nVerification:\n{n.Verification}\nResult:\n{n.Output ?? "（无输出）"}")
            .ToList();
        var blocked = state.SwarmNodes.Where(n => n.IsBlocked).Select(n => n.NodeId).ToList();
        if (blocked.Count > 0)
            parts.Add($"已屏蔽子代理（不参与本次验收）: {string.Join(", ", blocked)}");
        return string.Join("\n\n", parts);
    }

    private async Task<GoalEvaluationResult> EvaluateObjectiveAsync(
        string objective,
        string? verification,
        List<string> constraints,
        string output,
        CancellationToken ct) {
        var evaluationObjective = string.IsNullOrWhiteSpace(verification)
            ? objective
            : $"{objective}\n\nVerification:\n{verification}";
        return await _deps.Evaluator.EvaluateAsync(
            evaluationObjective,
            constraints,
            output,
            ct).ConfigureAwait(false)
            ?? GoalEvaluationResult.NotCompleted("评估器未返回结果");
    }
}