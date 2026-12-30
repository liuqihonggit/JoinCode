namespace Core.Agents.Coordinator;

public sealed partial class SwarmService {
    private static readonly string[] LlmInfraErrorMarkers = [
        "insufficient_quota",
        "quota_exceeded",
        "quota",
        "rate_limit",
        "rate limit",
        "429",
        "billing",
        "balance",
        "配额",
        "余额不足",
        "credit"
    ];

    private void OnBeeStalledSignal(SubAgentStallSignal signal) {
        if (_disposeCts.IsCancellationRequested) return;
        if (!_mailbox.Writer.TryWrite(new StallSignalCmd(signal))) {
            _logger?.LogWarning("[SWARM:STALL] 邮箱已满，丢弃卡死信号: agent={AgentId}", signal.AgentId);
        }
    }

    private async Task<object?> HandleStallSignalAsync(StallSignalCmd c) {
        var ct = _disposeCts.Token;
        if (!_routes.TryGetValue(c.Signal.AgentId, out var route)) return null;
        var record = await GetOrLoadRecordAsync(route.SwarmId, ct).ConfigureAwait(false);
        var node = record?.Nodes.FirstOrDefault(n =>
            string.Equals(n.NodeId.Value, route.NodeId, StringComparison.Ordinal) && n.AgentId == c.Signal.AgentId);
        if (record is null || node is null || node.Status != SwarmBeeState.Running) return null;
        node.Status = SwarmBeeState.Stalled;
        node.Error = $"stalled:{c.Signal.Kind}";
        await PublishEventAsync(
            record,
            SwarmEventKinds.BeeStalled,
            node.NodeId,
            $"节点 {node.NodeId} 卡死告警（{c.Signal.Kind}），未自动终止；最后活跃 {c.Signal.LastActivityAt:O}。请主代理决定 interrupt/replace/继续。",
            ct: ct).ConfigureAwait(false);
        return null;
    }

    private void AppendSnapshot(SwarmBeeRecord node) {
        var keep = Math.Max(1, _options.SnapshotKeepRounds);
        var snapshot = new SwarmBeeSnapshot {
            Attempt = node.Attempt,
            Status = node.Status,
            Error = node.Error,
            Output = node.Output,
            At = node.CompletedAt ?? _clock.GetUtcNow()
        };
        if (node.Snapshots.Count > 0 && node.Snapshots[^1].Attempt == node.Attempt) {
            node.Snapshots[^1] = snapshot;
        } else {
            node.Snapshots.Add(snapshot);
        }
        TrimSnapshots(node, keep);
    }

    private void TrimSnapshots(SwarmBeeRecord node) => TrimSnapshots(node, Math.Max(1, _options.SnapshotKeepRounds));

    private static void TrimSnapshots(SwarmBeeRecord node, int keep) {
        var overflow = node.Snapshots.Count - keep;
        if (overflow > 0) node.Snapshots.RemoveRange(0, overflow);
    }

    private static string BuildSnapshotSummary(SwarmBeeRecord node) {
        if (node.Snapshots.Count == 0) return string.Empty;
        var lines = new List<string> {
            $"历史尝试快照（最近 {node.Snapshots.Count} 条）:"
        };
        foreach (var snapshot in node.Snapshots) {
            var detail = !string.IsNullOrWhiteSpace(snapshot.Error) ? snapshot.Error : snapshot.Output;
            lines.Add($"- 第 {snapshot.Attempt} 次 {snapshot.Status}: {Truncate(detail, 200)}");
        }
        return string.Join("\n", lines);
    }

    private static string ClassifyBeeError(string? error) {
        var text = string.IsNullOrWhiteSpace(error) ? "子代理执行失败" : error;
        if (text.StartsWith("llm_infra_error:", StringComparison.Ordinal)) return text;
        return LlmInfraErrorMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase))
            ? $"llm_infra_error: {text}"
            : text;
    }

    private async Task CascadeCancelOnFaultAsync(SwarmCommand command, Exception fault) {
        var swarmId = command switch {
            GetCmd get => (SwarmId?)get.SwarmId,
            DeleteCmd delete => delete.SwarmId,
            ControlCmd control => control.SwarmId,
            _ => null
        };
        if (swarmId is null || swarmId.Value.IsEmpty) return;
        try {
            await CancelInFlightOnFaultAsync(swarmId.Value, fault, CancellationToken.None).ConfigureAwait(false);
        } catch (Exception cascadeEx) {
            _logger?.LogError(cascadeEx, "[SWARM:FAULT] 异常级联取消在途蜜蜂失败: swarm={SwarmId}", swarmId.Value);
        }
    }

    /// <summary>
    /// 异常级联取消 — 蜂群命令处理发生未预期异常时，立即停止该群所有在途蜜蜂并持久化失败快照，
    /// 避免主代理仍在运行而后台蜜蜂被遗弃。
    /// </summary>
    internal async Task CancelInFlightOnFaultAsync(SwarmId swarmId, Exception fault, CancellationToken ct = default) {
        var record = await GetOrLoadRecordAsync(swarmId, ct).ConfigureAwait(false);
        if (record is null) return;
        var now = _clock.GetUtcNow();
        foreach (var node in record.Nodes.Where(n => n.Status is SwarmBeeState.Running or SwarmBeeState.Stalled)) {
            if (node.AgentId is { } agentId) {
                _routes.Remove(agentId);
                _trackTasks.Remove(agentId);
                await TryStopAgentAsync(agentId, ct).ConfigureAwait(false);
            }
            node.Status = SwarmBeeState.Failed;
            node.Error = $"swarm_fault: {Truncate(fault.Message, 700)}";
            node.CompletedAt = now;
            AppendSnapshot(node);
        }
        await PersistRecordAsync(record, ct).ConfigureAwait(false);
        await TryFinalizeSwarmAsync(record, ct).ConfigureAwait(false);
    }
}