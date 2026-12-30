namespace Core.Agents.Coordinator;

public sealed partial class SwarmService {
    private const int MaxStoredEvents = 64;

    private string GetSessionDir(SessionId sessionId) => _fs.CombinePath(_baseDir, sessionId.Value);

    private string GetRecordPath(SessionId sessionId, SwarmId swarmId) =>
        _fs.CombinePath(GetSessionDir(sessionId), $"{swarmId.Value}.json");

    private async Task EnsureSessionLoadedAsync(SessionId sessionId, CancellationToken ct) {
        if (_loadedSessions.Contains(sessionId)) return;
        _loadedSessions.Add(sessionId);
        var dir = GetSessionDir(sessionId);
        if (!_fs.DirectoryExists(dir)) return;
        foreach (var file in _fs.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly)) {
            var record = await ReadRecordFileAsync(file, ct).ConfigureAwait(false);
            if (record is not null) _records.TryAdd(record.SwarmId, record);
        }
    }

    private async Task EnsureAllLoadedAsync(CancellationToken ct) {
        if (!_fs.DirectoryExists(_baseDir)) return;
        foreach (var file in _fs.EnumerateFiles(_baseDir, "*.json", SearchOption.AllDirectories)) {
            var record = await ReadRecordFileAsync(file, ct).ConfigureAwait(false);
            if (record is not null) _records.TryAdd(record.SwarmId, record);
        }
    }

    private async Task<SwarmRecord?> ReadRecordFileAsync(string path, CancellationToken ct) {
        try {
            var json = await _fs.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            return RelaxedJsonSerializer.Deserialize<SwarmRecord>(json, SwarmJsonContext.Default);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogWarning(ex, "[SWARM:STORE] 读取蜂群记录失败: {Path}", path);
            return null;
        }
    }

    private async Task PersistRecordAsync(SwarmRecord record, CancellationToken ct) {
        var dir = GetSessionDir(record.SessionId);
        _fs.CreateDirectory(dir);
        var path = GetRecordPath(record.SessionId, record.SwarmId);
        var json = RelaxedJsonSerializer.Serialize(record, SwarmJsonContext.Default);
        var tempPath = path + ".tmp";
        await _fs.WriteAllTextAsync(tempPath, json, ct).ConfigureAwait(false);
        _fs.MoveFile(tempPath, path, overwrite: true);
        _logger?.LogDebug("[SWARM:STORE] 持久化蜂群 {SwarmId} 状态={State} 节点数={Count}",
            record.SwarmId, record.State, record.Nodes.Count);
    }

    private static SwarmRecord CloneRecord(SwarmRecord record) {
        var json = RelaxedJsonSerializer.Serialize(record, SwarmJsonContext.Default);
        return RelaxedJsonSerializer.Deserialize<SwarmRecord>(json, SwarmJsonContext.Default) ?? record;
    }

    private async Task<SwarmRecord?> GetOrLoadRecordAsync(SwarmId swarmId, CancellationToken ct) {
        if (swarmId.IsEmpty) return null;
        if (_records.TryGetValue(swarmId, out var existing)) return existing;
        if (!_fs.DirectoryExists(_baseDir)) return null;
        var fileName = $"{swarmId.Value}.json";
        foreach (var file in _fs.EnumerateFiles(_baseDir, "*.json", SearchOption.AllDirectories)) {
            if (!string.Equals(Path.GetFileName(file), fileName, StringComparison.Ordinal)) continue;
            var record = await ReadRecordFileAsync(file, ct).ConfigureAwait(false);
            if (record is null) return null;
            _records[swarmId] = record;
            return record;
        }
        return null;
    }

    private async Task PublishEventAsync(
        SwarmRecord record, string kind, BeeNodeId? nodeId, string summary, DeferredScopeReport? report = null, CancellationToken ct = default) {
        if (record.Shadow) return;
        record.Sequence += 1;
        var evt = new SwarmEvent {
            SwarmId = record.SwarmId,
            Sequence = record.Sequence,
            Kind = kind,
            Batch = record.Batch,
            NodeId = nodeId,
            Summary = Truncate(summary, 600),
            Report = report
        };
        record.Events.Add(evt);
        TrimEvents(record);
        await PersistRecordAsync(record, ct).ConfigureAwait(false);
        await WakeAsync(record, evt, ct).ConfigureAwait(false);
    }

    private static void TrimEvents(SwarmRecord record) {
        var overflow = record.Events.Count - MaxStoredEvents;
        if (overflow > 0) record.Events.RemoveRange(0, overflow);
    }

    private async Task WakeAsync(SwarmRecord record, SwarmEvent evt, CancellationToken ct) {
        if (_waker is null) return;
        var text = BuildEventXml(evt);
        var reason = evt.Kind is SwarmEventKinds.SwarmUnmet or SwarmEventKinds.BeeFailed or SwarmEventKinds.BeeInterrupted or SwarmEventKinds.BeeStalled
            ? WakeReason.AgentFailed
            : WakeReason.AgentCompleted;
        try {
            var outcome = await _waker.WakeAsync(record.SessionId, reason, text, ct).ConfigureAwait(false);
            _logger?.LogInformation("[SWARM:WAKE] swarm={SwarmId} seq={Seq} kind={Kind} outcome={Outcome}",
                record.SwarmId, evt.Sequence, evt.Kind, outcome);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogWarning(ex, "[SWARM:WAKE] 唤醒投递失败: swarm={SwarmId} seq={Seq}", record.SwarmId, evt.Sequence);
        }
    }

    private static string BuildEventXml(SwarmEvent evt) {
        var swarmId = System.Security.SecurityElement.Escape(evt.SwarmId.Value) ?? string.Empty;
        var kind = System.Security.SecurityElement.Escape(evt.Kind) ?? string.Empty;
        var summary = System.Security.SecurityElement.Escape(evt.Summary) ?? string.Empty;
        var nodeAttr = evt.NodeId is not { IsEmpty: false }
            ? string.Empty
            : $" node_id=\"{System.Security.SecurityElement.Escape(evt.NodeId.Value.Value)}\"";
        var batchAttr = evt.Batch.HasValue ? $" batch=\"{evt.Batch.Value}\"" : string.Empty;
        return $"<swarm_event swarm_id=\"{swarmId}\" seq=\"{evt.Sequence}\" kind=\"{kind}\"{batchAttr}{nodeAttr}>\n{summary}\n</swarm_event>";
    }

    private static string Truncate(string? text, int max) {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Length <= max ? text : text[..max] + "…";
    }
}