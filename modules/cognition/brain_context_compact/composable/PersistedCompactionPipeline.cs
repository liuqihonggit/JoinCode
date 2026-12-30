namespace Core.Context.Compact;

/// <summary>持久化压缩算子（DSG085）— 异步执行，可能写索引/档案或切换会话窗口，结果写入统一状态。</summary>
public interface IPersistedCompactionStage {
    /// <summary>算子描述。</summary>
    CompactionStageDescriptor Descriptor { get; }
    /// <summary>是否应在本轮执行。</summary>
    /// <param name="context">持久化压缩上下文。</param>
    /// <returns>需要执行返回 true。</returns>
    bool ShouldExecute(PersistedCompactionContext context);
    /// <summary>执行算子并更新 <see cref="PersistedCompactionContext.State"/>。</summary>
    /// <param name="context">持久化压缩上下文。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>算子执行结果。</returns>
    Task<PersistedCompactionStageResult> ExecuteAsync(PersistedCompactionContext context, CancellationToken cancellationToken = default);
}

/// <summary>持久化压缩上下文（DSG085）。</summary>
public sealed class PersistedCompactionContext {
    /// <summary>构造持久化压缩上下文。</summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="messages">规范对话历史（未做请求级微压缩）。</param>
    /// <param name="trigger">触发方式。</param>
    /// <param name="triggerTokens">触发时 token 占用。</param>
    /// <param name="contextWindowTokens">上下文窗口 token。</param>
    /// <param name="proposal">可选压缩提案。</param>
    public PersistedCompactionContext(
        SessionId sessionId,
        IReadOnlyList<ApiMessage> messages,
        CompactTrigger trigger = CompactTrigger.Auto,
        int triggerTokens = 0,
        int contextWindowTokens = 0,
        CompactionProposal? proposal = null) {
        ArgumentNullException.ThrowIfNull(messages);
        SessionId = sessionId;
        Messages = messages;
        Trigger = trigger;
        TriggerTokens = triggerTokens;
        ContextWindowTokens = contextWindowTokens;
        Proposal = proposal ?? CompactionProposal.Empty;
    }

    /// <summary>会话标识。</summary>
    public SessionId SessionId { get; }
    /// <summary>规范历史消息。</summary>
    public IReadOnlyList<ApiMessage> Messages { get; }
    /// <summary>触发方式。</summary>
    public CompactTrigger Trigger { get; }
    /// <summary>触发时 token 占用。</summary>
    public int TriggerTokens { get; }
    /// <summary>上下文窗口 token。</summary>
    public int ContextWindowTokens { get; }
    /// <summary>压缩提案。</summary>
    public CompactionProposal Proposal { get; }
    /// <summary>可变执行状态（管线失败时整体回滚到上一步快照）。</summary>
    public PersistedCompactionState State { get; set; } = new();
}

/// <summary>持久化压缩统一执行状态（DSG085）。</summary>
public sealed class PersistedCompactionState {
    /// <summary>是否已切换会话窗口。</summary>
    public bool WindowSwitched { get; set; }
    /// <summary>是否仅记录影子索引/台账（未切窗）。</summary>
    public bool ShadowRecorded { get; set; }
    /// <summary>MapReduce 根节点标识。</summary>
    public RootMapId? RootMapId { get; set; }
    /// <summary>Handoff 事件标识。</summary>
    public HandoffId? HandoffId { get; set; }
    /// <summary>交接文档原文（供结果复用与展示）。</summary>
    public string? HandoffDocument { get; set; }
    /// <summary>Map 分块数。</summary>
    public int ChunkCount { get; set; }
    /// <summary>移出当前窗口的消息数。</summary>
    public int MessagesRemoved { get; set; }
    /// <summary>保留在当前窗口的消息数。</summary>
    public int MessagesPreserved { get; set; }
    /// <summary>压缩后估算 token。</summary>
    public int PostCompactTokens { get; set; }
    /// <summary>回退/失败原因。</summary>
    public string? FallbackReason { get; set; }

    /// <summary>克隆状态（管线步骤快照）。</summary>
    /// <returns>独立状态副本。</returns>
    public PersistedCompactionState Clone() => new() {
        WindowSwitched = WindowSwitched,
        ShadowRecorded = ShadowRecorded,
        RootMapId = RootMapId,
        HandoffId = HandoffId,
        HandoffDocument = HandoffDocument,
        ChunkCount = ChunkCount,
        MessagesRemoved = MessagesRemoved,
        MessagesPreserved = MessagesPreserved,
        PostCompactTokens = PostCompactTokens,
        FallbackReason = FallbackReason,
    };
}

/// <summary>持久化算子执行结果。</summary>
/// <param name="Status">执行状态。</param>
/// <param name="Detail">补充说明。</param>
public sealed record PersistedCompactionStageResult(CompactionStageStatus Status, string? Detail = null);

/// <summary>持久化管线执行结果。</summary>
public sealed class PersistedCompactionResult {
    /// <summary>计划标识。</summary>
    public required PlanId PlanId { get; init; }
    /// <summary>管线是否成功完成（含全部跳过）。</summary>
    public required bool Succeeded { get; init; }
    /// <summary>是否有持久化算子实际生效。</summary>
    public required bool Changed { get; init; }
    /// <summary>失败原因；成功为 null。</summary>
    public string? FailureReason { get; init; }
    /// <summary>执行后的统一状态。</summary>
    public required PersistedCompactionState State { get; init; }
    /// <summary>算子追踪。</summary>
    public required IReadOnlyList<CompactionStageTraceEntry> Trace { get; init; }
    /// <summary>非致命 warning（如策略建议被忽略）。</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>持久化压缩管线（DSG085）— 顺序执行持久化算子，失败回滚当步状态并终止。</summary>
public sealed class PersistedCompactionPipeline {
    private readonly IReadOnlyList<IPersistedCompactionStage> _stages;

    /// <summary>构造持久化管线。</summary>
    /// <param name="planId">计划标识。</param>
    /// <param name="stages">持久化算子集合（按 Descriptor.Order 排序执行）。</param>
    public PersistedCompactionPipeline(PlanId planId, IEnumerable<IPersistedCompactionStage> stages) {
        if (planId.IsEmpty)
            throw new ArgumentException("计划标识不能为空", nameof(planId));
        ArgumentNullException.ThrowIfNull(stages);
        PlanId = planId;
        var ordered = stages.OrderBy(stage => stage.Descriptor.Order).ToList();
        foreach (var stage in ordered) {
            if (stage.Descriptor.Scope != CompactionScope.Persisted || stage.Descriptor.HostExecuted)
                throw new InvalidOperationException($"持久化管线只能装配可执行的 Persisted 算子: {stage.Descriptor.Id}");
        }
        var duplicate = ordered.GroupBy(stage => stage.Descriptor.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException($"持久化管线存在重复算子: {duplicate.Key}");
        _stages = ordered;
    }

    /// <summary>计划标识。</summary>
    public PlanId PlanId { get; }

    /// <summary>执行持久化算子链。</summary>
    /// <param name="context">持久化压缩上下文。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>执行结果；失败时 State 已回滚到失败前一步快照。</returns>
    public async Task<PersistedCompactionResult> ExecuteAsync(
        PersistedCompactionContext context,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(context);
        var run = new PersistedRunState();
        foreach (var stage in _stages) {
            var failure = await RunStageAsync(stage, context, run, cancellationToken).ConfigureAwait(false);
            if (failure is null) continue;
            return new PersistedCompactionResult {
                PlanId = PlanId,
                Succeeded = false,
                Changed = run.Changed,
                FailureReason = failure,
                State = context.State,
                Trace = run.Trace,
            };
        }
        return new PersistedCompactionResult {
            PlanId = PlanId,
            Succeeded = true,
            Changed = run.Changed,
            State = context.State,
            Trace = run.Trace,
        };
    }

    private static async Task<string?> RunStageAsync(
        IPersistedCompactionStage stage,
        PersistedCompactionContext context,
        PersistedRunState run,
        CancellationToken cancellationToken) {
        if (!stage.ShouldExecute(context)) {
            run.Trace.Add(new CompactionStageTraceEntry {
                StageId = StageId.From(stage.Descriptor.Id),
                Status = CompactionStageStatus.Skipped,
                Detail = "precondition_not_met",
            });
            return null;
        }

        var snapshot = context.State.Clone();
        PersistedCompactionStageResult result;
        try {
            result = await stage.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            var reason = $"{stage.Descriptor.Id}: {ex.GetType().Name}: {ex.Message}";
            return Rollback(run, context, stage, snapshot, reason);
        }

        if (result.Status == CompactionStageStatus.Failed) {
            var reason = result.Detail ?? $"{stage.Descriptor.Id}_failed";
            return Rollback(run, context, stage, snapshot, reason);
        }
        if (result.Status == CompactionStageStatus.Applied) {
            if (stage.Descriptor.MaySwitchWindow && !HasWindowCredential(stage, context.State, out var credentialError)) {
                run.Changed = false;
                return Rollback(run, context, stage, snapshot, credentialError ?? "window_credential_missing");
            }
            run.Changed = true;
        }
        run.Trace.Add(new CompactionStageTraceEntry {
            StageId = StageId.From(stage.Descriptor.Id),
            Status = result.Status,
            Detail = result.Detail,
        });
        return null;
    }

    private static string Rollback(
        PersistedRunState run,
        PersistedCompactionContext context,
        IPersistedCompactionStage stage,
        PersistedCompactionState snapshot,
        string? reason) {
        context.State = snapshot;
        run.Trace.Add(new CompactionStageTraceEntry {
            StageId = StageId.From(stage.Descriptor.Id),
            Status = CompactionStageStatus.Failed,
            Detail = reason,
        });
        return reason ?? $"{stage.Descriptor.Id}_failed";
    }

    private sealed class PersistedRunState {
        /// <summary>算子追踪。</summary>
        public List<CompactionStageTraceEntry> Trace { get; } = [];
        /// <summary>是否有生效算子。</summary>
        public bool Changed { get; set; }
    }

    private static bool HasWindowCredential(
        IPersistedCompactionStage stage,
        PersistedCompactionState state,
        out string? failureReason) {
        if (!state.WindowSwitched) {
            failureReason = $"{stage.Descriptor.Id} 标记生效但未切换窗口";
            return false;
        }
        if (stage.Descriptor.Kind == CompactionStageKind.ChunkMapReduce && (state.RootMapId ?? default).IsEmpty) {
            failureReason = "chunk-map-reduce 切窗缺少 rootMapId";
            return false;
        }
        if (stage.Descriptor.Kind == CompactionStageKind.Handoff
            && (state.HandoffId ?? default).IsEmpty
            && string.IsNullOrWhiteSpace(state.HandoffDocument)) {
            failureReason = "handoff 切窗缺少 handoffId 与交接文档";
            return false;
        }
        failureReason = null;
        return true;
    }
}
