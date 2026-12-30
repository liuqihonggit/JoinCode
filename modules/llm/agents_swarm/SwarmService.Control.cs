namespace Core.Agents.Coordinator;

public sealed partial class SwarmService {
    private async Task<object?> HandleListAsync(ListCmd c) {
        var ct = _disposeCts.Token;
        var filterSession = c.SessionId;
        if (filterSession is { } sessionId) await EnsureSessionLoadedAsync(sessionId, ct).ConfigureAwait(false);
        else await EnsureAllLoadedAsync(ct).ConfigureAwait(false);
        var items = _records.Values
            .Where(r => filterSession is null || r.SessionId == filterSession.Value)
            .OrderBy(r => r.CreatedAt)
            .Select(CloneRecord)
            .ToList();
        return (IReadOnlyList<SwarmRecord>)items;
    }

    private async Task<object?> HandleGetAsync(GetCmd c) {
        var record = await GetOrLoadRecordAsync(c.SwarmId, _disposeCts.Token).ConfigureAwait(false);
        return record is null ? null : CloneRecord(record);
    }

    private async Task<object?> HandleWaitQueryAsync(WaitQueryCmd c) {
        var ct = _disposeCts.Token;
        await EnsureSessionLoadedAsync(c.SessionId, ct).ConfigureAwait(false);
        var scoped = _records.Values
            .Where(r => r.SessionId == c.SessionId && (c.SwarmIds is null || c.SwarmIds.Count == 0 || c.SwarmIds.Contains(r.SwarmId)))
            .OrderBy(r => r.CreatedAt)
            .ToList();
        var events = new List<SwarmEvent>();
        foreach (var record in scoped) {
            if (!_waitCursors.TryGetValue(record.SwarmId, out var delivered)) {
                delivered = [];
                _waitCursors[record.SwarmId] = delivered;
            }
            var fresh = record.Events
                .Where(e => !delivered.Contains(e.Sequence))
                .Where(e => c.BeeNodeId is not { IsEmpty: false } || string.Equals(e.NodeId?.Value, c.BeeNodeId.Value.Value, StringComparison.Ordinal))
                .ToList();
            if (fresh.Count == 0) continue;
            events.AddRange(fresh);
            foreach (var ev in fresh) delivered.Add(ev.Sequence);
        }
        var pending = scoped.Any(r => !r.Shadow && r.State is SwarmLifecycleState.Queued or SwarmLifecycleState.Running or SwarmLifecycleState.Deleting);
        return new SwarmWaitResult { Events = events, Pending = pending };
    }

    private async Task<object?> HandleDeleteAsync(DeleteCmd c) {
        var ct = _disposeCts.Token;
        var record = await GetOrLoadRecordAsync(c.SwarmId, ct).ConfigureAwait(false);
        if (record is null) return false;
        if (record.State is SwarmLifecycleState.Deleted or SwarmLifecycleState.Deleting) return true;
        TransitionState(record, SwarmLifecycleState.Deleting);
        var now = _clock.GetUtcNow();
        var agentIds = new List<AgentId>();
        foreach (var node in record.Nodes.Where(n => n.Status is SwarmBeeState.Running or SwarmBeeState.Pending or SwarmBeeState.Stalled)) {
            if (node.AgentId is { } agentId) {
                var partial = await CapturePartialOutputAsync(agentId, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(partial)) node.Output = Truncate(partial, 4000);
                _routes.Remove(agentId);
                _trackTasks.Remove(agentId);
                agentIds.Add(agentId);
            }
            node.Status = SwarmBeeState.Interrupted;
            node.Error = "swarm_deleted";
            node.CompletedAt = now;
            AppendSnapshot(node);
        }
        await PersistRecordAsync(record, ct).ConfigureAwait(false);
        _deleteTasks.Add(RunDeleteCleanupAsync(record.SwarmId, agentIds));
        return true;
    }

    private async Task RunDeleteCleanupAsync(SwarmId swarmId, IReadOnlyList<AgentId> agentIds) {
        using var graceCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
        graceCts.CancelAfter(Math.Max(1, _options.DeleteGraceMs));
        var ct = graceCts.Token;
        try {
            await Task.WhenAll(agentIds.Select(async agentId => {
                await TryStopAgentAsync(agentId, ct).ConfigureAwait(false);
                await CleanupWorktreeAsync(agentId, ct).ConfigureAwait(false);
            })).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            if (!_disposeCts.IsCancellationRequested) {
                _logger?.LogWarning("[SWARM:DELETE] 删除宽限 {GraceMs}ms 到期，未完成取消的蜜蜂转后台收尾并继续归档: swarm={SwarmId}",
                    _options.DeleteGraceMs, swarmId);
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[SWARM:DELETE] 后台清理异常，继续归档: swarm={SwarmId}", swarmId);
        }
        if (_disposeCts.IsCancellationRequested) return;
        var command = new DeleteCleanupCompletedCmd(swarmId);
        try {
            await _mailbox.Writer.WriteAsync(command, _disposeCts.Token).ConfigureAwait(false);
            await command.Reply.Task.ConfigureAwait(false);
        } catch (OperationCanceledException) {
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "[SWARM:DELETE] 回传删除完成失败: swarm={SwarmId}", swarmId);
        }
    }

    private async Task<object?> HandleDeleteCleanupCompletedAsync(DeleteCleanupCompletedCmd c) {
        var ct = _disposeCts.Token;
        var record = await GetOrLoadRecordAsync(c.SwarmId, ct).ConfigureAwait(false);
        if (record is null || record.State is SwarmLifecycleState.Deleted) return null;
        TransitionState(record, SwarmLifecycleState.Deleted);
        record.CompletedAt = _clock.GetUtcNow();
        _waitCursors.Remove(record.SwarmId);
        await PersistRecordAsync(record, ct).ConfigureAwait(false);
        await PublishEventAsync(record, SwarmEventKinds.SwarmDeleted, null, $"蜂群 {record.SwarmId} 已删除并归档", ct: ct).ConfigureAwait(false);
        return null;
    }

    private async Task<object?> HandleRehydrateAsync(RehydrateCmd c) {
        var ct = _disposeCts.Token;
        var dir = GetSessionDir(c.SessionId);
        _loadedSessions.Add(c.SessionId);
        if (!_fs.DirectoryExists(dir)) return 0;
        var count = 0;
        foreach (var file in _fs.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly)) {
            var record = await ReadRecordFileAsync(file, ct).ConfigureAwait(false);
            if (record is null) continue;
            _records[record.SwarmId] = record;
            count++;
            await CloseOrphanRecordAsync(record, ct).ConfigureAwait(false);
        }
        return count;
    }

    private async Task CloseOrphanRecordAsync(SwarmRecord record, CancellationToken ct) {
        if (record.Shadow) return;
        if (record.State == SwarmLifecycleState.Deleting) {
            TransitionState(record, SwarmLifecycleState.Deleted);
            record.CompletedAt = _clock.GetUtcNow();
            await PersistRecordAsync(record, ct).ConfigureAwait(false);
            return;
        }
        if (record.State is not (SwarmLifecycleState.Queued or SwarmLifecycleState.Running)) return;
        var now = _clock.GetUtcNow();
        foreach (var node in record.Nodes.Where(n => n.Status is SwarmBeeState.Pending or SwarmBeeState.Running or SwarmBeeState.Stalled)) {
            node.Status = SwarmBeeState.Failed;
            node.Error = "orphan_after_restart: 进程重启后未恢复，已收口";
            node.CompletedAt = now;
        }
        TransitionState(record, SwarmLifecycleState.Running);
        await TryFinalizeSwarmAsync(record, ct).ConfigureAwait(false);
    }

    private async Task<object?> HandleControlAsync(ControlCmd c) {
        var ct = _disposeCts.Token;
        var record = await GetOrLoadRecordAsync(c.SwarmId, ct).ConfigureAwait(false);
        if (record is null) return SwarmControlResult.Fail($"找不到蜂群 {c.SwarmId}");
        var action = (c.Request.Action ?? string.Empty).Trim().ToLowerInvariant();
        return action switch {
            "status" => BuildStatusResult(record, c.Request),
            "stop" => await StopNodesAsync(record, c.Request, ct).ConfigureAwait(false),
            "restart" => await RestartNodesAsync(record, c.Request, ct).ConfigureAwait(false),
            "block" => await BlockNodesAsync(record, c.Request, ct).ConfigureAwait(false),
            "unblock" => await UnblockNodesAsync(record, c.Request, ct).ConfigureAwait(false),
            "interrupt" => await InterruptNodesAsync(record, c.Request, ct).ConfigureAwait(false),
            "replace" => await ReplaceNodesAsync(record, c.Request, ct).ConfigureAwait(false),
            "deliver_verification" => await DeliverVerificationAsync(record, c.Request, ct).ConfigureAwait(false),
            _ => SwarmControlResult.Fail("未知动作，支持 status/stop/restart/block/unblock/interrupt/replace/deliver_verification")
        };
    }

    private static SwarmControlResult BuildStatusResult(SwarmRecord record, SwarmControlRequest request) {
        var active = record.Nodes.Where(n => n.Status != SwarmBeeState.Replaced).ToList();
        var selected = request.All || request.NodeIds.Count == 0
            ? active
            : active.Where(n => request.NodeIds.Any(sel => MatchesSelector(record, n, sel))).ToList();
        if (request.Except.Count > 0)
            selected = selected.Where(n => !request.Except.Any(sel => MatchesSelector(record, n, sel))).ToList();
        if (selected.Count == 0) return SwarmControlResult.Fail("没有匹配的子代理。" + FormatNodeCatalog(record));
        var lines = selected.Select(n => {
            var index = IndexOfNode(record, n);
            return $"#{index} {n.NodeId} [{n.Status}] attempt={n.Attempt} variant={n.Variant} objective={Truncate(n.Objective, 80)}" +
                (n.Error is null ? string.Empty : $" error={Truncate(n.Error, 120)}") +
                (string.IsNullOrWhiteSpace(n.Output) ? string.Empty : $" output={Truncate(n.Output, 160)}");
        });
        var header = $"蜂群 {record.SwarmId} 状态={record.State} 批次=B{record.Batch} shadow={record.Shadow} 节点数={active.Count}";
        var report = record.Report is null
            ? string.Empty
            : $"\n回抛：{record.Report.Reason} deferred={record.Report.DeferredItems.Count}/{record.Spec.AcceptanceItems.Count}";
        return SwarmControlResult.Ok(header + "\n" + string.Join("\n", lines) + report,
            selected.Select(n => $"#{IndexOfNode(record, n)}").ToList());
    }

    private static string FormatNodeCatalog(SwarmRecord record) =>
        "\n节点目录：" + string.Join("; ", record.Nodes.Where(n => n.Status != SwarmBeeState.Replaced)
            .Select(n => $"#{IndexOfNode(record, n)} {n.NodeId}({n.Status})"));

    private static int IndexOfNode(SwarmRecord record, SwarmBeeRecord node) => record.Nodes.IndexOf(node) + 1;

    private static bool MatchesSelector(SwarmRecord record, SwarmBeeRecord node, string selector) {
        var text = selector.Trim();
        if (string.Equals(text, node.NodeId.Value, StringComparison.Ordinal)) return true;
        var trimmed = text.StartsWith('#') ? text[1..] : text;
        return int.TryParse(trimmed, out var index) && IndexOfNode(record, node) == index;
    }

    private static List<SwarmBeeRecord> SelectRequested(SwarmRecord record, SwarmControlRequest request) {
        var active = record.Nodes.Where(n => n.Status != SwarmBeeState.Replaced).ToList();
        var selected = request.All
            ? active
            : active.Where(n => request.NodeIds.Any(sel => MatchesSelector(record, n, sel))).ToList();
        if (request.Except.Count == 0) return selected;
        return selected.Where(n => !request.Except.Any(sel => MatchesSelector(record, n, sel))).ToList();
    }

    private async Task<SwarmControlResult> StopNodesAsync(SwarmRecord record, SwarmControlRequest request, CancellationToken ct) {
        var selected = SelectRequested(record, request);
        if (selected.Count == 0) return SwarmControlResult.Fail("没有匹配的子代理。" + FormatNodeCatalog(record));
        var affected = new List<string>();
        var now = _clock.GetUtcNow();
        foreach (var node in selected.Where(n => n.Status is SwarmBeeState.Pending or SwarmBeeState.Running or SwarmBeeState.Stalled)) {
            await StopRunningAgentAsync(node, ct, capturePartialOutput: true).ConfigureAwait(false);
            node.Status = SwarmBeeState.Interrupted;
            node.Error = request.Reason ?? "主代理停止";
            node.CompletedAt = now;
            AppendSnapshot(node);
            affected.Add($"#{IndexOfNode(record, node)}");
            await PublishEventAsync(record, SwarmEventKinds.BeeInterrupted, node.NodeId,
                $"节点 {node.NodeId} 已停止（{FormatPartialOutput(node.Output)}）：{node.Error}", ct: ct).ConfigureAwait(false);
        }
        if (affected.Count == 0) return SwarmControlResult.Ok("没有需要停止的活动节点。", []);
        if (record.State is SwarmLifecycleState.Completed or SwarmLifecycleState.Unmet) TransitionState(record, SwarmLifecycleState.Running);
        await TryFinalizeSwarmAsync(record, ct).ConfigureAwait(false);
        return SwarmControlResult.Ok($"已停止 {affected.Count} 个节点。", affected);
    }

    private async Task<SwarmControlResult> InterruptNodesAsync(SwarmRecord record, SwarmControlRequest request, CancellationToken ct) {
        var selected = SelectRequested(record, request);
        if (selected.Count == 0) return SwarmControlResult.Fail("没有匹配的子代理。" + FormatNodeCatalog(record));
        var affected = new List<string>();
        var partials = new List<string>();
        var now = _clock.GetUtcNow();
        foreach (var node in selected.Where(n => n.Status is SwarmBeeState.Pending or SwarmBeeState.Running or SwarmBeeState.Stalled)) {
            await StopRunningAgentAsync(node, ct, capturePartialOutput: true).ConfigureAwait(false);
            node.Status = SwarmBeeState.Interrupted;
            node.Error = request.Reason ?? "主代理打断";
            node.CompletedAt = now;
            AppendSnapshot(node);
            affected.Add($"#{IndexOfNode(record, node)}");
            if (!string.IsNullOrWhiteSpace(node.Output)) partials.Add($"{node.NodeId}: {Truncate(node.Output, 160)}");
            await PublishEventAsync(record, SwarmEventKinds.BeeInterrupted, node.NodeId,
                $"节点 {node.NodeId} 被打断（{FormatPartialOutput(node.Output)}）：{node.Error}", ct: ct).ConfigureAwait(false);
        }
        if (affected.Count == 0) return SwarmControlResult.Ok("没有可打断的运行节点。", []);
        if (record.State is SwarmLifecycleState.Completed or SwarmLifecycleState.Unmet) TransitionState(record, SwarmLifecycleState.Running);
        await TryFinalizeSwarmAsync(record, ct).ConfigureAwait(false);
        var detail = partials.Count > 0 ? " 回灌部分输出：" + string.Join(" | ", partials) : " 无可提取部分输出。";
        return SwarmControlResult.Ok($"已打断 {affected.Count} 个节点，可在同边界内 replace 或 restart。{detail}", affected);
    }

    private async Task<SwarmControlResult> RestartNodesAsync(SwarmRecord record, SwarmControlRequest request, CancellationToken ct) {
        var selected = SelectRequested(record, request);
        if (selected.Count == 0) return SwarmControlResult.Fail("没有匹配的子代理。" + FormatNodeCatalog(record));
        var affected = new List<string>();
        foreach (var node in selected.Where(n => n.Status is SwarmBeeState.Failed or SwarmBeeState.Interrupted or SwarmBeeState.Blocked)) {
            node.Status = SwarmBeeState.Pending;
            node.Error = null;
            node.AgentId = null;
            node.CompletedAt = null;
            node.Attempt += 1;
            affected.Add($"#{IndexOfNode(record, node)}");
        }
        if (affected.Count == 0) return SwarmControlResult.Ok("没有可重启的节点（已完成节点保持不变）。", []);
        TransitionState(record, SwarmLifecycleState.Running);
        record.CompletedAt = null;
        record.Report = null;
        await PersistRecordAsync(record, ct).ConfigureAwait(false);
        await ScheduleReadyNodesAsync(record).ConfigureAwait(false);
        return SwarmControlResult.Ok($"已重启 {affected.Count} 个节点。", affected);
    }

    private async Task<SwarmControlResult> BlockNodesAsync(SwarmRecord record, SwarmControlRequest request, CancellationToken ct) {
        var selected = SelectRequested(record, request);
        if (selected.Count == 0) return SwarmControlResult.Fail("没有匹配的子代理。" + FormatNodeCatalog(record));
        var affected = new List<string>();
        var now = _clock.GetUtcNow();
        foreach (var node in selected.Where(n => n.Status is SwarmBeeState.Pending or SwarmBeeState.Running or SwarmBeeState.Stalled)) {
            await StopRunningAgentAsync(node, ct, capturePartialOutput: true).ConfigureAwait(false);
            node.Status = SwarmBeeState.Blocked;
            node.Error = request.Reason ?? "主代理屏蔽";
            node.CompletedAt = now;
            AppendSnapshot(node);
            affected.Add($"#{IndexOfNode(record, node)}");
        }
        if (affected.Count == 0) return SwarmControlResult.Ok("没有可屏蔽的节点。", []);
        if (record.State is SwarmLifecycleState.Completed or SwarmLifecycleState.Unmet) TransitionState(record, SwarmLifecycleState.Running);
        await PersistRecordAsync(record, ct).ConfigureAwait(false);
        await TryFinalizeSwarmAsync(record, ct).ConfigureAwait(false);
        return SwarmControlResult.Ok($"已屏蔽 {affected.Count} 个节点。", affected);
    }

    private async Task<SwarmControlResult> UnblockNodesAsync(SwarmRecord record, SwarmControlRequest request, CancellationToken ct) {
        var selected = SelectRequested(record, request);
        if (selected.Count == 0) return SwarmControlResult.Fail("没有匹配的子代理。" + FormatNodeCatalog(record));
        var affected = new List<string>();
        foreach (var node in selected.Where(n => n.Status == SwarmBeeState.Blocked)) {
            node.Status = SwarmBeeState.Pending;
            node.Error = null;
            node.CompletedAt = null;
            affected.Add($"#{IndexOfNode(record, node)}");
        }
        if (affected.Count == 0) return SwarmControlResult.Ok("没有处于屏蔽状态的节点。", []);
        TransitionState(record, SwarmLifecycleState.Running);
        record.CompletedAt = null;
        record.Report = null;
        await PersistRecordAsync(record, ct).ConfigureAwait(false);
        await ScheduleReadyNodesAsync(record).ConfigureAwait(false);
        return SwarmControlResult.Ok($"已解除屏蔽 {affected.Count} 个节点。", affected);
    }

    private async Task<SwarmControlResult> ReplaceNodesAsync(SwarmRecord record, SwarmControlRequest request, CancellationToken ct) {
        var selected = SelectRequested(record, request);
        if (selected.Count == 0) return SwarmControlResult.Fail("没有匹配的子代理。" + FormatNodeCatalog(record));
        if (record.State is SwarmLifecycleState.Deleting or SwarmLifecycleState.Deleted)
            return SwarmControlResult.Fail($"蜂群 {record.SwarmId} 处于 {record.State}，不能替换节点。");
        var affected = new List<string>();
        var now = _clock.GetUtcNow();
        foreach (var old in selected.Where(n => n.Status is SwarmBeeState.Pending or SwarmBeeState.Running or SwarmBeeState.Failed or SwarmBeeState.Interrupted or SwarmBeeState.Blocked or SwarmBeeState.Stalled)) {
            await StopRunningAgentAsync(old, ct, capturePartialOutput: true).ConfigureAwait(false);
            var replacement = CreateReplacementRecord(record, old, now);
            old.Status = SwarmBeeState.Replaced;
            old.CompletedAt = now;
            AppendSnapshot(old);
            CopySnapshots(old, replacement);
            foreach (var node in record.Nodes.Where(n => n.DependsOn.Contains(old.NodeId.Value, StringComparer.Ordinal))) {
                node.DependsOn = node.DependsOn.Select(d => string.Equals(d, old.NodeId.Value, StringComparison.Ordinal) ? replacement.NodeId.Value : d).ToList();
            }
            record.Nodes.Add(replacement);
            affected.Add(replacement.NodeId.Value);
        }
        if (affected.Count == 0) return SwarmControlResult.Ok("没有可替换的节点（已完成节点保持不变）。", []);
        TransitionState(record, SwarmLifecycleState.Running);
        record.CompletedAt = null;
        record.Report = null;
        await PersistRecordAsync(record, ct).ConfigureAwait(false);
        await ScheduleReadyNodesAsync(record).ConfigureAwait(false);
        return SwarmControlResult.Ok($"已替换 {affected.Count} 个节点：{string.Join(", ", affected)}", affected);
    }

    private static void CopySnapshots(SwarmBeeRecord old, SwarmBeeRecord replacement) {
        replacement.Snapshots = old.Snapshots.Select(snapshot => new SwarmBeeSnapshot {
            Attempt = snapshot.Attempt,
            Status = snapshot.Status,
            Error = snapshot.Error,
            Output = snapshot.Output,
            At = snapshot.At
        }).ToList();
    }

    private static SwarmBeeRecord CreateReplacementRecord(SwarmRecord record, SwarmBeeRecord old, DateTime now) {
        var attempt = old.Attempt + 1;
        var newId = $"{old.NodeId}-r{attempt}";
        while (record.Nodes.Any(n => string.Equals(n.NodeId.Value, newId, StringComparison.Ordinal))) {
            attempt++;
            newId = $"{old.NodeId}-r{attempt}";
        }
        return new SwarmBeeRecord {
            NodeId = BeeNodeId.From(newId),
            Objective = old.Objective,
            Verification = old.Verification,
            DependsOn = [.. old.DependsOn],
            Variant = old.Variant,
            Model = old.Model,
            AllowedPaths = [.. old.AllowedPaths],
            Constraints = [.. old.Constraints],
            AcceptanceItems = [.. old.AcceptanceItems],
            Status = SwarmBeeState.Pending,
            Attempt = attempt,
            ReplacedFrom = old.NodeId.Value
        };
    }

    private async Task StopRunningAgentAsync(SwarmBeeRecord node, CancellationToken ct, bool capturePartialOutput = false) {
        if (node.Status != SwarmBeeState.Running || node.AgentId is not { } agentId) return;
        if (capturePartialOutput) {
            var partial = await CapturePartialOutputAsync(agentId, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(partial)) node.Output = Truncate(partial, 4000);
        }
        _routes.Remove(agentId);
        _trackTasks.Remove(agentId);
        await TryStopAgentAsync(agentId, ct).ConfigureAwait(false);
        node.AgentId = null;
    }

    /// <summary>停止前抓取蜜蜂已产出的部分输出（内容流 → 工具结果 → 最后活动文本），供 interrupt/replace 回灌。</summary>
    private async Task<string?> CapturePartialOutputAsync(AgentId agentId, CancellationToken ct) {
        try {
            var history = await _agentService.GetAgentActivityHistoryAsync(agentId, ct).ConfigureAwait(false);
            if (history is { Count: > 0 }) {
                var contents = history
                    .Where(e => e.Type == AgentActivityType.Content && !string.IsNullOrWhiteSpace(e.Text))
                    .Select(e => e.Text.Trim())
                    .TakeLast(20)
                    .ToList();
                if (contents.Count > 0) return string.Join("\n", contents);
                var toolResults = history
                    .Where(e => e.Type is AgentActivityType.ToolCallEnd or AgentActivityType.ToolProgress && !string.IsNullOrWhiteSpace(e.Text))
                    .Select(e => e.Text.Trim())
                    .TakeLast(6)
                    .ToList();
                if (toolResults.Count > 0) return string.Join("\n", toolResults);
            }
            var running = await _agentService.GetRunningAgentByIdAsync(agentId, ct).ConfigureAwait(false);
            return running?.FinalOutput ?? running?.LastActivityText;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogDebug(ex, "[SWARM:BEE] 提取蜜蜂部分输出失败: agent={AgentId}", agentId);
            return null;
        }
    }

    private static string FormatPartialOutput(string? output) =>
        string.IsNullOrWhiteSpace(output) ? "无可提取部分输出" : $"回灌部分输出={Truncate(output, 240)}";

    /// <summary>主代理把编译/测试输出回灌给运行中验证蜂（或指定节点）；同时落记录供后续验证蜂启动时注入。</summary>
    private async Task<SwarmControlResult> DeliverVerificationAsync(SwarmRecord record, SwarmControlRequest request, CancellationToken ct) {
        var output = request.Output?.Trim();
        if (string.IsNullOrWhiteSpace(output))
            return SwarmControlResult.Fail("deliver_verification 需要非空的 output（主代理编译/测试输出）。");
        if (record.State is SwarmLifecycleState.Deleting or SwarmLifecycleState.Deleted)
            return SwarmControlResult.Fail($"蜂群 {record.SwarmId} 处于 {record.State}，不能回灌验证输出。");
        var delivery = new SwarmVerificationDelivery {
            SwarmId = record.SwarmId,
            NodeId = request.NodeIds.Count == 1 && !string.IsNullOrWhiteSpace(request.NodeIds[0]) ? BeeNodeId.From(request.NodeIds[0]) : null,
            Output = Truncate(output, 4000),
            Success = request.Success,
            Commands = NullIfBlank(request.Commands),
            DeliveredAt = _clock.GetUtcNow()
        };
        record.VerificationDeliveries.Add(delivery);
        const int maxDeliveries = 8;
        if (record.VerificationDeliveries.Count > maxDeliveries)
            record.VerificationDeliveries.RemoveRange(0, record.VerificationDeliveries.Count - maxDeliveries);

        var active = record.Nodes.Where(n => n.Status != SwarmBeeState.Replaced).ToList();
        var targets = request.NodeIds.Count > 0
            ? active.Where(n => request.NodeIds.Any(sel => MatchesSelector(record, n, sel))).ToList()
            : active.Where(n => string.Equals(n.Variant, "verification", StringComparison.Ordinal)).ToList();
        var message = BuildVerificationDeliveryMessage(delivery);
        var delivered = new List<string>();
        var failed = new List<string>();
        foreach (var node in targets.Where(n => n.Status is SwarmBeeState.Running or SwarmBeeState.Stalled)) {
            if (node.AgentId is not { } agentId) continue;
            try {
                var ok = await _agentService.SendMessageToAgentAsync(agentId, message, ct).ConfigureAwait(false);
                if (ok) delivered.Add(node.NodeId.Value); else failed.Add(node.NodeId.Value);
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                _logger?.LogWarning(ex, "[SWARM:VERIFY] 回灌验证输出失败: swarm={SwarmId} node={NodeId}", record.SwarmId, node.NodeId);
                failed.Add(node.NodeId.Value);
            }
        }
        await PersistRecordAsync(record, ct).ConfigureAwait(false);
        var summary = delivered.Count > 0
            ? $"主代理编译/测试输出已回灌给 {delivered.Count} 个运行中节点（{string.Join(",", delivered)}）：success={delivery.Success} {Truncate(delivery.Output, 260)}"
            : $"主代理编译/测试输出已记录于蜂群 {record.SwarmId}，待验证蜂启动时注入（success={delivery.Success}）";
        if (failed.Count > 0) summary += $"；投递失败节点={string.Join(",", failed)}";
        await PublishEventAsync(record, SwarmEventKinds.VerificationDelivered, null, summary, ct: ct).ConfigureAwait(false);
        return SwarmControlResult.Ok(summary, delivered);
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string BuildVerificationDeliveryMessage(SwarmVerificationDelivery delivery) =>
        "<verification_delivery>\n" +
        $"swarm_id={delivery.SwarmId.Value} success={(delivery.Success ? "true" : "false")} commands={delivery.Commands ?? "未记录"}\n" +
        "主代理已完成编译/测试，输出如下，请据此继续核对并给出 PASS/FAIL 与证据；不要自行重跑构建或测试命令：\n" +
        delivery.Output + "\n</verification_delivery>";

    private async Task TryStopAgentAsync(AgentId agentId, CancellationToken ct) {
        try {
            await _agentService.StopAgentAsync(agentId, ct).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogWarning(ex, "[SWARM:BEE] 停止蜜蜂失败: agent={AgentId}", agentId);
        }
    }

    private async Task CleanupWorktreeAsync(AgentId agentId, CancellationToken ct) {
        if (_worktreeManager is null) return;
        try {
            await _worktreeManager.ForceRemoveWorktreeAsync(agentId, ct).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogWarning(ex, "[SWARM:BEE] 回收 worktree 失败: agent={AgentId}", agentId);
        }
    }
}