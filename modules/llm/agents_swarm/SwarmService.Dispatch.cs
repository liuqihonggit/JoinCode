namespace Core.Agents.Coordinator;

public sealed partial class SwarmService {
    private static readonly FrozenSet<string> BeeDeniedTools = FrozenSet.Create(
        StringComparer.Ordinal,
        "agent",
        "fork",
        "subagent_control",
        "plan_agent",
        "explore_agent",
        "verification_agent",
        "general_agent",
        "guide_agent",
        "swarm_spawn",
        "swarm_batch",
        "swarm_delete",
        "swarm_list",
        "swarm_status",
        "swarm_control",
        "swarm_wait");

    /// <summary>调度所有依赖已完成的 Pending 节点；真正创建子代理在后台执行，不阻塞控制面邮箱。</summary>
    private Task ScheduleReadyNodesAsync(SwarmRecord record) {
        if (record.State != SwarmLifecycleState.Running) return Task.CompletedTask;
        var byId = record.Nodes
            .Where(n => n.Status != SwarmBeeState.Replaced)
            .GroupBy(n => n.NodeId.Value, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var ready = record.Nodes
            .Where(n => n.Status == SwarmBeeState.Pending && n.DependsOn.All(dep =>
                byId.TryGetValue(dep, out var depNode) && depNode.Status == SwarmBeeState.Completed))
            .ToList();
        foreach (var node in ready) StartBee(record, node);
        return Task.CompletedTask;
    }

    private void StartBee(SwarmRecord record, SwarmBeeRecord node) {
        node.Status = SwarmBeeState.Running;
        node.StartedAt = _clock.GetUtcNow();
        node.Error = null;
        var runtime = BuildRuntimeContext(record, node);
        var options = BuildSpawnOptions(record, node, runtime);
        _spawnTasks.Add(SpawnBeeInBackgroundAsync(record.SwarmId, node.NodeId, node.Attempt, options));
    }

    private async Task SpawnBeeInBackgroundAsync(SwarmId swarmId, BeeNodeId nodeId, int attempt, AgentSpawnOptions options) {
        AgentId? agentId = null;
        string? error = null;
        try {
            var info = await _agentService.SpawnAgentAsync(options, _disposeCts.Token).ConfigureAwait(false);
            agentId = AgentId.From(info.Id);
        } catch (OperationCanceledException) when (_disposeCts.IsCancellationRequested) {
            return;
        } catch (Exception ex) {
            error = ex.Message;
        }
        var command = new BeeSpawnedCmd(swarmId, nodeId, attempt, agentId, error);
        try {
            await _mailbox.Writer.WriteAsync(command, _disposeCts.Token).ConfigureAwait(false);
            await command.Reply.Task.ConfigureAwait(false);
        } catch (OperationCanceledException) {
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[SWARM:BEE] 回传蜜蜂启动结果失败: swarm={SwarmId} node={NodeId}", swarmId, nodeId);
        }
    }

    private async Task<object?> HandleBeeSpawnedAsync(BeeSpawnedCmd c) {
        var ct = _disposeCts.Token;
        var record = await GetOrLoadRecordAsync(c.SwarmId, ct).ConfigureAwait(false);
        var node = record?.Nodes.FirstOrDefault(n =>
            n.Attempt == c.Attempt && string.Equals(n.NodeId.Value, c.NodeId.Value, StringComparison.Ordinal));
        if (record is null || node is null || node.Status != SwarmBeeState.Running) {
            if (c.AgentId is { } orphan && !orphan.IsEmpty) {
                await TryStopAgentAsync(orphan, ct).ConfigureAwait(false);
                await CleanupWorktreeAsync(orphan, ct).ConfigureAwait(false);
            }
            return null;
        }
        if (c.AgentId is not { } beeAgentId || beeAgentId.IsEmpty) {
            await FailNodeAsync(record, node, $"spawn_failed: {c.Error ?? "子代理启动返回空标识"}", ct).ConfigureAwait(false);
            return null;
        }
        var agentId = beeAgentId;
        node.AgentId = agentId;
        _routes[agentId] = new BeeRoute(record.SwarmId, node.NodeId.Value);
        _trackTasks[agentId] = TrackBeeAsync(agentId);
        await PersistRecordAsync(record, ct).ConfigureAwait(false);
        _logger?.LogInformation("[SWARM:BEE] 启动蜜蜂 swarm={SwarmId} node={NodeId} agent={AgentId} variant={Variant}",
            record.SwarmId, node.NodeId, agentId, node.Variant);
        return null;
    }

    private SwarmRuntimeContext BuildRuntimeContext(SwarmRecord record, SwarmBeeRecord node) {
        var spec = record.Spec;
        var allowed = node.AllowedPaths.Count > 0 ? node.AllowedPaths : spec.Boundaries.AllowedPaths;
        var boundaries = new SwarmBoundaries {
            AllowedPaths = [.. allowed],
            ForbiddenPaths = [.. spec.Boundaries.ForbiddenPaths],
            Project = spec.Boundaries.Project,
            Docs = spec.Boundaries.Docs
        };
        return new SwarmRuntimeContext {
            SwarmId = record.SwarmId,
            NodeId = node.NodeId,
            Batch = record.Batch,
            Variant = node.Variant,
            Boundaries = boundaries,
            Constraints = [.. spec.Constraints, .. node.Constraints],
            Model = node.Model
        };
    }

    private AgentSpawnOptions BuildSpawnOptions(SwarmRecord record, SwarmBeeRecord node, SwarmRuntimeContext runtime) {
        var variant = ExecutorVariantExtensions.FromValue(node.Variant) ?? ExecutorVariant.Code;
        var isWrite = SwarmDagValidator.IsWriteVariant(node.Variant);
        var isolation = isWrite && _worktreeManager?.IsWorktreeIsolationEnabled == true
            ? AgentIsolationMode.Worktree
            : AgentIsolationMode.None;
        var model = _options.AllowModelPassthrough ? node.Model : null;
        return new AgentSpawnOptions {
            Description = $"[{record.SwarmId}:{node.NodeId}] {Truncate(node.Objective, 120)}",
            Prompt = BuildBeePrompt(record, node, runtime),
            Role = AgentRole.Executor,
            Variant = variant,
            RunInBackground = true,
            IsolationMode = isolation,
            Model = model,
            Name = $"{record.SwarmId.Value}:{node.NodeId}",
            DeniedTools = _options.RoleIsolation ? BeeDeniedTools : null,
            PermissionMode = BackgroundExecutionPolicy.ModeValue,
            FreshContext = true,
            SwarmContext = runtime
        };
    }

    private static string BuildBeePrompt(SwarmRecord record, SwarmBeeRecord node, SwarmRuntimeContext runtime) {
        var spec = record.Spec;
        var boundaries = runtime.Boundaries;
        return PromptResourceLoader.Default.RenderBlock("continuation", "swarm_node_prompt", new Dictionary<string, string> {
            ["swarm_id"] = record.SwarmId.Value,
            ["batch"] = record.Batch.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["node_id"] = node.NodeId.Value,
            ["variant"] = node.Variant,
            ["objective"] = node.Objective,
            ["verification"] = string.IsNullOrWhiteSpace(node.Verification)
                ? "未单独指定；以节点 Objective 的交付结果和可复现验证证据为准"
                : node.Verification,
            ["scope_items"] = FormatItems(spec.ScopeItems),
            ["acceptance_items"] = FormatItems(spec.AcceptanceItems),
            ["out_of_scope"] = FormatItems(spec.OutOfScope),
            ["allowed_paths"] = FormatItems(boundaries.AllowedPaths),
            ["forbidden_paths"] = FormatItems(boundaries.ForbiddenPaths),
            ["project"] = string.IsNullOrWhiteSpace(boundaries.Project) ? "未指定" : boundaries.Project,
            ["docs"] = string.IsNullOrWhiteSpace(boundaries.Docs) ? "未指定（docs 默认只读；除非 Allowed Paths 显式包含文档路径）" : boundaries.Docs,
            ["constraints"] = FormatItems(runtime.Constraints),
            ["previous_attempt"] = BuildPreviousAttempt(record, node),
            ["verification_deliveries"] = BuildVerificationDeliveries(record),
        });
    }

    private static string BuildVerificationDeliveries(SwarmRecord record) {
        if (record.VerificationDeliveries.Count == 0) return "无（主代理尚未回灌编译/测试输出）";
        var delivery = record.VerificationDeliveries[^1];
        return $"主代理回灌（success={(delivery.Success ? "true" : "false")}，命令={delivery.Commands ?? "未记录"}，时间={delivery.DeliveredAt:O}）：\n{delivery.Output}";
    }

    private static string FormatItems(IReadOnlyList<string> items) =>
        items.Count == 0 ? "无" : string.Join("\n", items.Select(x => $"- {x}"));

    private static string BuildPreviousAttempt(SwarmRecord record, SwarmBeeRecord node) {
        if (node.ReplacedFrom is null && node.Snapshots.Count == 0) {
            return "无（首次执行）";
        }
        if (node.Snapshots.Count > 0) {
            var summary = BuildSnapshotSummary(node);
            return string.IsNullOrWhiteSpace(node.ReplacedFrom)
                ? summary
                : $"替换自节点 {node.ReplacedFrom}\n{summary}";
        }
        var previous = record.Nodes.FirstOrDefault(n => string.Equals(n.NodeId.Value, node.ReplacedFrom, StringComparison.Ordinal));
        if (previous is null) {
            return $"替换自 {node.ReplacedFrom}（前次节点记录不可用）";
        }
        var lines = new List<string> {
            $"替换自节点 {previous.NodeId}（第 {previous.Attempt} 次尝试）"
        };
        if (!string.IsNullOrWhiteSpace(previous.Error)) {
            lines.Add($"失败/打断原因: {previous.Error}");
        }
        if (!string.IsNullOrWhiteSpace(previous.Output)) {
            lines.Add($"前次输出摘要:\n{Truncate(previous.Output, 600)}");
        }
        if (previous.ChangedFiles.Count > 0) {
            lines.Add($"前次变更文件: {string.Join(", ", previous.ChangedFiles)}");
        }
        return string.Join("\n", lines);
    }

    private async Task TrackBeeAsync(AgentId agentId) {
        AgentResult? result = null;
        string? error = null;
        try {
            result = await _agentService.WaitForAgentAsync(agentId, _disposeCts.Token).WaitAsync(_disposeCts.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            return;
        } catch (Exception ex) {
            error = ex.Message;
        }
        var command = new NodeCompletedCmd(agentId, result, error);
        try {
            await _mailbox.Writer.WriteAsync(command, _disposeCts.Token).ConfigureAwait(false);
            await command.Reply.Task.ConfigureAwait(false);
        } catch (OperationCanceledException) {
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[SWARM:BEE] 回传节点完成失败: agent={AgentId}", agentId);
        }
    }

    private async Task<object?> HandleNodeCompletedAsync(NodeCompletedCmd c) {
        if (!_routes.Remove(c.AgentId, out var route)) return null;
        _trackTasks.Remove(c.AgentId);
        var record = await GetOrLoadRecordAsync(route.SwarmId, _disposeCts.Token).ConfigureAwait(false);
        var node = record?.Nodes.FirstOrDefault(n => string.Equals(n.NodeId.Value, route.NodeId, StringComparison.Ordinal));
        if (record is null || node is null) return null;
        if (node.AgentId != c.AgentId || node.Status is not (SwarmBeeState.Running or SwarmBeeState.Stalled)) return null;
        await ApplyNodeCompletionAsync(record, node, c, _disposeCts.Token).ConfigureAwait(false);
        return null;
    }

    private async Task ApplyNodeCompletionAsync(SwarmRecord record, SwarmBeeRecord node, NodeCompletedCmd completed, CancellationToken ct) {
        node.CompletedAt = _clock.GetUtcNow();
        if (completed.Result is not null) node.TokensUsed = completed.Result.TokensUsed;
        if (completed.Result is null) {
            await FailNodeAsync(record, node, $"wait_failed: {completed.Error ?? "等待子代理完成异常"}", ct).ConfigureAwait(false);
            return;
        }
        if (!completed.Result.Success) {
            node.Output = Truncate(completed.Result.Output, 2000);
            await FailNodeAsync(record, node, completed.Result.Error ?? "子代理执行失败", ct).ConfigureAwait(false);
            return;
        }
        await CompleteNodeAsync(record, node, completed.Result, ct).ConfigureAwait(false);
    }

    private async Task FailNodeAsync(SwarmRecord record, SwarmBeeRecord node, string error, CancellationToken ct) {
        node.Status = SwarmBeeState.Failed;
        node.Error = Truncate(ClassifyBeeError(error), 800);
        AppendSnapshot(node);
        await PublishEventAsync(record, SwarmEventKinds.BeeFailed, node.NodeId,
            $"节点 {node.NodeId} 失败：{node.Error}", ct: ct).ConfigureAwait(false);
        await TryFinalizeSwarmAsync(record, ct).ConfigureAwait(false);
    }

    private async Task CompleteNodeAsync(SwarmRecord record, SwarmBeeRecord node, AgentResult result, CancellationToken ct) {
        if (node.AgentId is { } agentId) await FillWorktreeInfoAsync(node, agentId, ct).ConfigureAwait(false);
        var boundaryError = await AuditWorktreeBoundaryAsync(record, node, ct).ConfigureAwait(false);
        if (boundaryError is not null) {
            node.Status = SwarmBeeState.Failed;
            node.Error = boundaryError;
            AppendSnapshot(node);
            await PublishEventAsync(record, SwarmEventKinds.BeeFailed, node.NodeId,
                $"节点 {node.NodeId} 写边界审计未通过，拒绝合并：{boundaryError}", ct: ct).ConfigureAwait(false);
            await TryFinalizeSwarmAsync(record, ct).ConfigureAwait(false);
            return;
        }
        var mergeError = await MergeWorktreeIfNeededAsync(node, ct).ConfigureAwait(false);
        if (mergeError is not null) {
            node.Status = SwarmBeeState.Failed;
            node.Error = mergeError;
            AppendSnapshot(node);
            await PublishEventAsync(record, SwarmEventKinds.BeeFailed, node.NodeId,
                $"节点 {node.NodeId} 合并失败：{mergeError}", ct: ct).ConfigureAwait(false);
            await TryFinalizeSwarmAsync(record, ct).ConfigureAwait(false);
            return;
        }
        node.Status = SwarmBeeState.Completed;
        node.Output = Truncate(result.Output, 4000);
        node.Error = null;
        foreach (var file in node.ChangedFiles) {
            if (!record.ChangedFiles.Contains(file, StringComparer.Ordinal)) record.ChangedFiles.Add(file);
        }
        AppendSnapshot(node);
        _logger?.LogInformation("[SWARM:BEE] 蜜蜂完成 swarm={SwarmId} node={NodeId} changed={Count}",
            record.SwarmId, node.NodeId, node.ChangedFiles.Count);
        await PublishEventAsync(record, SwarmEventKinds.BeeCompleted, node.NodeId,
            $"节点 {node.NodeId} 完成：{Truncate(result.Output, 300)}", ct: ct).ConfigureAwait(false);
        await ScheduleReadyNodesAsync(record).ConfigureAwait(false);
        await TryFinalizeSwarmAsync(record, ct).ConfigureAwait(false);
    }

    private async Task FillWorktreeInfoAsync(SwarmBeeRecord node, AgentId agentId, CancellationToken ct) {
        if (_worktreeManager is null) return;
        try {
            var session = await _worktreeManager.GetWorktreeSessionAsync(agentId, ct).ConfigureAwait(false);
            if (session is null) return;
            node.WorktreePath ??= session.WorktreePath;
            node.WorktreeBranch ??= session.BranchName;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogWarning(ex, "[SWARM:BEE] 读取 worktree 会话失败: agent={AgentId}", agentId);
        }
    }

    /// <summary>
    /// 节点收口 diff 审计 — 写蜂完成前检查 worktree 内相对 HEAD 的改动与未跟踪文件，
    /// 任一文件越出节点有效 allowed_paths 或命中 forbidden_paths 即返回 <c>boundary_violation</c> 并拒绝合并。
    /// 未启用进程服务或无 worktree 时跳过（只读蜂不审计）。
    /// </summary>
    private async Task<string?> AuditWorktreeBoundaryAsync(SwarmRecord record, SwarmBeeRecord node, CancellationToken ct) {
        if (_processService is null || string.IsNullOrWhiteSpace(node.WorktreePath) || !SwarmDagValidator.IsWriteVariant(node.Variant))
            return null;
        var worktree = node.WorktreePath;
        var tracked = await RunGitNameListAsync(worktree, ["-C", worktree, "diff", "--name-only", "HEAD"], ct).ConfigureAwait(false);
        if (tracked.Error is not null) return tracked.Error;
        var untracked = await RunGitNameListAsync(worktree, ["-C", worktree, "ls-files", "--others", "--exclude-standard"], ct).ConfigureAwait(false);
        if (untracked.Error is not null) return untracked.Error;

        var allowed = node.AllowedPaths.Count > 0 ? node.AllowedPaths : record.Spec.Boundaries.AllowedPaths;
        var forbidden = record.Spec.Boundaries.ForbiddenPaths;
        var violations = tracked.Files.Concat(untracked.Files)
            .Select(SwarmPathMatcher.Normalize)
            .Where(file => file.Length > 0 && !SwarmPathMatcher.IsPathAllowed(file, allowed, forbidden))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return violations.Count == 0 ? null : $"boundary_violation: {string.Join(", ", violations)}";
    }

    private async Task<(IReadOnlyList<string> Files, string? Error)> RunGitNameListAsync(
        string worktree, IReadOnlyList<string> arguments, CancellationToken ct) {
        if (_processService is null) return ([], null);
        var result = await _processService.ExecuteAsync(new ProcessOptions {
            FileName = "git",
            ArgumentList = arguments,
            WorkingDirectory = worktree,
            TimeoutMs = 15000
        }, ct).ConfigureAwait(false);
        if (!result.Success)
            return ([], $"boundary_audit_failed: git exit={result.ExitCode} {Truncate(result.StandardError.Trim(), 300)}");
        var files = result.StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return (files, null);
    }

    private async Task<string?> MergeWorktreeIfNeededAsync(SwarmBeeRecord node, CancellationToken ct) {
        if (_mergeService is null || node.WorktreePath is null || !SwarmDagValidator.IsWriteVariant(node.Variant)) return null;
        if (node.AgentId is not { } agentId) return "merge_target_unknown";
        var session = _worktreeManager is null
            ? null
            : await _worktreeManager.GetWorktreeSessionAsync(agentId, ct).ConfigureAwait(false);
        var target = session?.OriginalCwd ?? session?.GitRootPath;
        if (string.IsNullOrWhiteSpace(target)) return "merge_target_unknown";
        var merge = await _mergeService.MergeToTargetAsync(node.WorktreePath, target, WorktreeMergeStrategy.Fail, ct).ConfigureAwait(false);
        if (!merge.IsSuccess) {
            var prefix = merge.HadConflicts ? "merge_conflict" : "merge_failed";
            var conflicts = merge.ConflictFiles.Count > 0 ? $" conflicts={string.Join(",", merge.ConflictFiles)}" : string.Empty;
            return $"{prefix}: {merge.Error}{conflicts}";
        }
        node.ChangedFiles = [.. merge.MergedFiles];
        return null;
    }

    private async Task TryFinalizeSwarmAsync(SwarmRecord record, CancellationToken ct) {
        if (record.State != SwarmLifecycleState.Running) return;
        MarkUnreachablePendingNodes(record);
        var activeNodes = record.Nodes.Where(n => n.Status != SwarmBeeState.Replaced).ToList();
        if (activeNodes.Count == 0 || activeNodes.Any(n => n.Status is SwarmBeeState.Pending or SwarmBeeState.Running or SwarmBeeState.Stalled)) return;
        var unresolved = activeNodes
            .Where(n => n.Status is SwarmBeeState.Failed or SwarmBeeState.Interrupted or SwarmBeeState.Blocked)
            .ToList();
        if (unresolved.Count == 0) {
            TransitionState(record, SwarmLifecycleState.Completed);
            record.CompletedAt = _clock.GetUtcNow();
            record.Report = null;
            _logger?.LogInformation("[SWARM:DONE] 蜂群完成: {SwarmId}", record.SwarmId);
            await PublishEventAsync(record, SwarmEventKinds.SwarmCompleted, null,
                $"蜂群 {record.SwarmId} 完成：{activeNodes.Count} 个节点全部完成", ct: ct).ConfigureAwait(false);
            return;
        }
        var report = BuildDeferredReport(record, activeNodes, unresolved);
        var deferredCount = report.DeferredItems.Count;
        var acceptanceCount = record.Spec.AcceptanceItems.Count;
        var ratio = deferredCount / (double)Math.Max(1, acceptanceCount);
        var completedCount = activeNodes.Count(n => n.Status == SwarmBeeState.Completed);
        var wholeScopeDeferred = completedCount == 0 || deferredCount >= acceptanceCount;
        var unmet = wholeScopeDeferred || ratio > _options.MaxDeferredRatio;
        record.Report = report;
        record.CompletedAt = _clock.GetUtcNow();
        _logger?.LogInformation("[SWARM:DONE] 蜂群终态: {SwarmId} state={State} unresolved={Count} ratio={Ratio:F2} threshold={Threshold:F2}",
            record.SwarmId, unmet ? SwarmLifecycleState.Unmet : SwarmLifecycleState.Completed, unresolved.Count, ratio, _options.MaxDeferredRatio);
        if (unmet) {
            TransitionState(record, SwarmLifecycleState.Unmet);
            await PublishEventAsync(record, SwarmEventKinds.SwarmUnmet, null,
                $"蜂群 {record.SwarmId} 未达成：{unresolved.Count} 个节点未解决（{string.Join(",", unresolved.Select(n => $"{n.NodeId}:{n.Status}"))}），DeferredRatio={ratio:F2}",
                report, ct).ConfigureAwait(false);
            return;
        }
        TransitionState(record, SwarmLifecycleState.Completed);
        await PublishEventAsync(record, SwarmEventKinds.SwarmCompleted, null,
            $"蜂群 {record.SwarmId} 部分完成：{completedCount}/{activeNodes.Count} 节点完成，回抛 {deferredCount}/{acceptanceCount} 验收项（DeferredRatio={ratio:F2} ≤ {_options.MaxDeferredRatio:F2}）",
            report, ct).ConfigureAwait(false);
    }

    /// <summary>将依赖已失败/中断/屏蔽/缺失的 Pending 节点收口为 Blocked，避免整群悬停 Running。</summary>
    private void MarkUnreachablePendingNodes(SwarmRecord record) {
        var byId = record.Nodes
            .Where(n => n.Status != SwarmBeeState.Replaced)
            .GroupBy(n => n.NodeId.Value, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        bool changed;
        do {
            changed = false;
            foreach (var node in record.Nodes.Where(n => n.Status == SwarmBeeState.Pending)) {
                var missing = false;
                string? blockingNode = null;
                SwarmBeeState blockingStatus = default;
                foreach (var dep in node.DependsOn) {
                    if (!byId.TryGetValue(dep, out var depNode)) {
                        missing = true;
                        break;
                    }
                    if (depNode.Status is SwarmBeeState.Pending or SwarmBeeState.Running or SwarmBeeState.Stalled or SwarmBeeState.Completed)
                        continue;
                    blockingNode = depNode.NodeId.Value;
                    blockingStatus = depNode.Status;
                    break;
                }
                if (!missing && blockingNode is null) continue;
                node.Status = SwarmBeeState.Blocked;
                node.Error = missing
                    ? "dependency_failed: 依赖节点不存在"
                    : $"dependency_failed: 依赖节点 {blockingNode} 状态 {blockingStatus}";
                node.CompletedAt = _clock.GetUtcNow();
                AppendSnapshot(node);
                changed = true;
            }
        } while (changed);
    }

    private sealed record DeferredMapping(List<string> Items, string Attribution);

    private static DeferredScopeReport BuildDeferredReport(
        SwarmRecord record, List<SwarmBeeRecord> activeNodes, List<SwarmBeeRecord> unresolved) {
        var completed = activeNodes.Where(n => n.Status == SwarmBeeState.Completed).ToList();
        var acceptance = record.Spec.AcceptanceItems;
        var scope = record.Spec.ScopeItems;
        var acceptanceMapping = MapUnmetItems(acceptance, activeNodes, unresolved, completed);
        var scopeMapping = MapUnmetItems(scope, activeNodes, unresolved, completed);
        var deferredAcceptance = acceptanceMapping.Items;
        var deferredScope = scopeMapping.Items;
        return new DeferredScopeReport {
            SwarmId = record.SwarmId,
            ScopeItem = string.Join("; ", scope),
            Reason = $"归因={acceptanceMapping.Attribution}/{scopeMapping.Attribution}；未解决节点：{string.Join("; ", unresolved.Select(n => $"{n.NodeId}({n.Status}: {Truncate(n.Error, 200)})"))}",
            Evidence = Truncate(string.Join("\n", completed.Select(n => $"{n.NodeId}: {Truncate(n.Output, 300)}")), 1500),
            SuggestedOwner = "main-agent",
            BoundarySuggestion = "可在同边界内 replace/restart，或调整 allowed_paths 后重提",
            CompletedScopeItems = scope.Where(s => !deferredScope.Contains(s, StringComparer.Ordinal)).ToList(),
            CompletedItems = acceptance.Where(a => !deferredAcceptance.Contains(a, StringComparer.Ordinal)).ToList(),
            DeferredItems = deferredAcceptance
        };
    }

    /// <summary>
    /// 按「节点显式验收映射 → 目标/验证文本关联 → 未完成占比估算」三级归因未达成项；
    /// 显式映射需覆盖所有未解决节点，避免部分节点漏标导致误报已完成。
    /// </summary>
    private static DeferredMapping MapUnmetItems(
        IReadOnlyList<string> items, List<SwarmBeeRecord> activeNodes, List<SwarmBeeRecord> unresolved, List<SwarmBeeRecord> completed) {
        if (items.Count == 0 || unresolved.Count == 0) return new DeferredMapping([], "none");
        if (unresolved.All(n => n.AcceptanceItems.Count > 0)) {
            var explicitItems = unresolved
                .SelectMany(n => n.AcceptanceItems)
                .Where(item => items.Contains(item, StringComparer.Ordinal))
                .ToHashSet(StringComparer.Ordinal);
            return new DeferredMapping(items.Where(explicitItems.Contains).ToList(), "node_mapping");
        }
        var textMatched = items.Where(item => unresolved.Any(n => MatchesNodeText(item, n))).ToList();
        if (textMatched.Count > 0) return new DeferredMapping(textMatched, "text_match");
        var count = CountDeferred(items.Count, completed.Count, activeNodes.Count);
        return new DeferredMapping(items.Skip(items.Count - count).ToList(), "estimated");
    }

    private static bool MatchesNodeText(string item, SwarmBeeRecord node) {
        var haystack = $"{node.Objective} {node.Verification} {string.Join(" ", node.AcceptanceItems)}";
        if (haystack.Contains(item, StringComparison.OrdinalIgnoreCase)) return true;
        var tokens = item.Split([' ', '\t', '，', ',', '、', ':', '：', ';', '；', '(', ')', '（', '）'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length >= 2)
            .ToList();
        if (tokens.Count == 0) return false;
        var hits = tokens.Count(t => haystack.Contains(t, StringComparison.OrdinalIgnoreCase));
        return hits >= Math.Max(2, (int)Math.Ceiling(tokens.Count * 0.6));
    }

    /// <summary>按未完成节点占比估算回抛条数；存在未解决项时至少 1 条，未完成任何节点时整包回抛。</summary>
    private static int CountDeferred(int total, int completed, int active) {
        if (total <= 0 || completed >= active) return 0;
        if (completed <= 0) return total;
        var pending = active - completed;
        return Math.Clamp((int)Math.Ceiling(total * pending / (double)active), 1, total);
    }
}