namespace Core.Agents.Coordinator;

public sealed partial class SwarmService {
    private async Task<object?> HandleSubmitAsync(SubmitCmd c) =>
        await SubmitCoreAsync(c.Spec, c.SessionId, _disposeCts.Token).ConfigureAwait(false);

    private async Task<object?> HandleSubmitBatchAsync(SubmitBatchCmd c) =>
        await SubmitBatchCoreAsync(c.Specs, c.SessionId, _disposeCts.Token).ConfigureAwait(false);

    private async Task<SwarmSubmitResult> SubmitCoreAsync(AtomicTaskSpec spec, SessionId sessionId, CancellationToken ct) {
        await EnsureSessionLoadedAsync(sessionId, ct).ConfigureAwait(false);
        var rejection = ValidateDag(spec);
        if (rejection is not null) return Reject(rejection);
        rejection = ValidateAdmission(spec, sessionId);
        return rejection is not null ? Reject(rejection) : await AcceptAsync(spec, sessionId, ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<SwarmSubmitResult>> SubmitBatchCoreAsync(
        IReadOnlyList<AtomicTaskSpec> specs, SessionId sessionId, CancellationToken ct) {
        if (specs is null || specs.Count == 0) return [];
        await EnsureSessionLoadedAsync(sessionId, ct).ConfigureAwait(false);
        var preErrors = BuildBatchPreErrors(specs);
        var results = new List<SwarmSubmitResult>(specs.Count);
        foreach (var (spec, index) in specs.Select((s, i) => (s, i))) {
            var error = preErrors[index] ?? ValidateAdmission(spec, sessionId);
            if (error is not null) {
                results.Add(Reject(error));
                continue;
            }
            results.Add(await AcceptAsync(spec, sessionId, ct).ConfigureAwait(false));
        }
        return results;
    }

    private string?[] BuildBatchPreErrors(IReadOnlyList<AtomicTaskSpec> specs) {
        var errors = new string?[specs.Count];
        var dagValid = new bool[specs.Count];
        foreach (var (spec, index) in specs.Select((s, i) => (s, i))) {
            errors[index] = ValidateDag(spec);
            dagValid[index] = errors[index] is null;
        }
        foreach (var (spec, index) in specs.Select((s, i) => (s, i)).Where(x => dagValid[x.i])) {
            var overlap = FindBatchOverlap(specs, index, dagValid);
            if (overlap is not null) errors[index] = overlap;
        }
        return errors;
    }

    private static string? FindBatchOverlap(IReadOnlyList<AtomicTaskSpec> specs, int index, bool[] dagValid) {
        var mine = specs[index].Boundaries?.AllowedPaths ?? [];
        foreach (var (other, otherIndex) in specs.Select((s, i) => (s, i))) {
            if (otherIndex == index || !dagValid[otherIndex]) continue;
            var pair = FindOverlap(mine, other.Boundaries?.AllowedPaths ?? []);
            if (pair.HasValue)
                return $"same_batch_path_overlap: 与同批第 {otherIndex + 1} 个蜂群路径重叠 ({pair.Value.A} ↔ {pair.Value.B})；请合并进一个蜂群或拆成前后两批";
        }
        return null;
    }

    private string? ValidateDag(AtomicTaskSpec spec) {
        var validation = SwarmDagValidator.Validate(spec, _options.MaxBeesPerSwarm);
        return validation.IsValid ? null : $"dag_invalid: {validation.ErrorSummary}";
    }

    private string? ValidateAdmission(AtomicTaskSpec spec, SessionId sessionId) {
        var depError = ValidateCrossDependencies(spec);
        if (depError is not null) return depError;
        var activeCount = _records.Values.Count(r => !r.Shadow && r.State is SwarmLifecycleState.Queued or SwarmLifecycleState.Running);
        if (activeCount >= _options.MaxActiveSwarms)
            return $"capacity_exceeded: 活跃蜂群已达上限 {_options.MaxActiveSwarms}，请等待现有蜂群收口或先 delete";
        return FindExistingBatchConflict(spec, sessionId);
    }

    private string? ValidateCrossDependencies(AtomicTaskSpec spec) {
        foreach (var dep in spec.DependsOn.Where(d => !string.IsNullOrWhiteSpace(d))) {
            var matched = _records.Values
                .Where(r => dep.Contains(r.SwarmId.Value, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var unmet = matched.FirstOrDefault(r => r.State is SwarmLifecycleState.Unmet or SwarmLifecycleState.Deleting or SwarmLifecycleState.Deleted);
            if (unmet is not null)
                return $"dependency_unmet: 依赖的前序蜂群 {unmet.SwarmId} 当前为 {unmet.State}，不得下发后序";
            var batchNo = ParseBatchToken(dep);
            if (batchNo is null) continue;
            var batchUnmet = _records.Values.FirstOrDefault(r => r.Batch == batchNo.Value && r.State == SwarmLifecycleState.Unmet);
            if (batchUnmet is not null)
                return $"dependency_unmet: 依赖的前序批次 B{batchNo.Value} 存在未达成蜂群 {batchUnmet.SwarmId}，不得下发后序";
        }
        return null;
    }

    private static int? ParseBatchToken(string dep) {
        var tokens = dep.Split([' ', '\t', '（', '(', ',', '，', ';', '；'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens) {
            if (token.Length < 2 || (token[0] != 'B' && token[0] != 'b')) continue;
            if (int.TryParse(token[1..], out var batch)) return batch;
        }
        return null;
    }

    private string? FindExistingBatchConflict(AtomicTaskSpec spec, SessionId sessionId) {
        var others = _records.Values
            .Where(r => r.SessionId == sessionId && r.Batch == spec.Batch && !r.Shadow
                && r.State is SwarmLifecycleState.Queued or SwarmLifecycleState.Running)
            .ToList();
        foreach (var other in others) {
            var pair = FindOverlap(spec.Boundaries.AllowedPaths, other.Spec.Boundaries.AllowedPaths);
            if (pair.HasValue)
                return $"same_batch_path_overlap: 与同批蜂群 {other.SwarmId} 路径重叠 ({pair.Value.A} ↔ {pair.Value.B})；请合并进一个蜂群或拆成前后两批";
        }
        return null;
    }

    private static (string A, string B)? FindOverlap(IEnumerable<string> left, IEnumerable<string> right) {
        var candidates = left.SelectMany(a => right.Select(b => (A: a, B: b)));
        foreach (var pair in candidates) {
            if (SwarmPathMatcher.PatternsOverlap(pair.A, pair.B)) return pair;
        }
        return null;
    }

    private static SwarmSubmitResult Reject(string message) => new() {
        Accepted = false,
        SwarmId = SwarmId.Empty,
        State = SwarmLifecycleState.Queued,
        Message = message
    };

    private async Task<SwarmSubmitResult> AcceptAsync(AtomicTaskSpec spec, SessionId sessionId, CancellationToken ct) {
        var now = _clock.GetUtcNow();
        _serial += 1;
        var swarmId = new SwarmId($"swarm_B{spec.Batch}_{_serial}_{now:yyyyMMddHHmmss}");
        var record = BuildRecord(swarmId, spec, sessionId, now);
        _records[swarmId] = record;
        if (_options.Shadow) {
            record.Shadow = true;
            await PersistRecordAsync(record, ct).ConfigureAwait(false);
            return new SwarmSubmitResult {
                Accepted = true,
                SwarmId = swarmId,
                Shadow = true,
                State = record.State,
                Message = $"影子模式：蜂群 {swarmId} 校验通过并已落记录，不启动蜜蜂、不发终态事件"
            };
        }
        TransitionState(record, SwarmLifecycleState.Running);
        await PersistRecordAsync(record, ct).ConfigureAwait(false);
        await ScheduleReadyNodesAsync(record).ConfigureAwait(false);
        await TryFinalizeSwarmAsync(record, ct).ConfigureAwait(false);
        return new SwarmSubmitResult {
            Accepted = true,
            SwarmId = swarmId,
            Shadow = false,
            State = record.State,
            Message = $"已受理蜂群 {swarmId}（{record.Nodes.Count} 个节点，批次 B{spec.Batch}）"
        };
    }

    private static SwarmRecord BuildRecord(SwarmId swarmId, AtomicTaskSpec spec, SessionId sessionId, DateTime now) => new() {
        SwarmId = swarmId,
        SessionId = sessionId,
        Batch = spec.Batch,
        CreatedAt = now,
        State = SwarmLifecycleState.Queued,
        Spec = spec,
        Nodes = spec.Nodes.Select(node => new SwarmBeeRecord {
            NodeId = BeeNodeId.From(node.Id),
            Objective = node.Objective,
            Verification = node.Verification,
            DependsOn = [.. node.DependsOn],
            Variant = SwarmDagValidator.ResolveVariant(node, spec),
            Model = node.Model ?? spec.Model,
            AllowedPaths = [.. node.AllowedPaths],
            Constraints = [.. node.Constraints],
            AcceptanceItems = [.. node.AcceptanceItems],
            Status = SwarmBeeState.Pending,
            Attempt = 1
        }).ToList()
    };
}