namespace Core.Context.Compact;

/// <summary>压缩零件描述目录（DSG085）— 算子与计划目录共享同一份不可变描述。</summary>
public static class CompactionPartDescriptors {
    /// <summary>请求级微压缩算子。</summary>
    public static readonly CompactionStageDescriptor Microcompact = new() {
        Id = "microcompact",
        Kind = CompactionStageKind.Microcompact,
        Scope = CompactionScope.Request,
        Order = 100,
        DisplayName = "microcompact",
    };

    /// <summary>MapReduce 分块折叠算子（内部完成 map → reduce → 索引 → 可选切窗与指针）。</summary>
    public static readonly CompactionStageDescriptor ChunkMapReduce = new() {
        Id = "chunk-map-reduce",
        Kind = CompactionStageKind.ChunkMapReduce,
        Scope = CompactionScope.Persisted,
        Order = 200,
        DisplayName = "chunk-map-reduce",
        RequiresModel = true,
        MaySwitchWindow = true,
        InjectsRecallPointers = true,
    };

    /// <summary>交接文档 + 硬切窗口算子。</summary>
    public static readonly CompactionStageDescriptor Handoff = new() {
        Id = "handoff",
        Kind = CompactionStageKind.Handoff,
        Scope = CompactionScope.Persisted,
        Order = 200,
        DisplayName = "handoff",
        RequiresModel = true,
        MaySwitchWindow = true,
    };

    /// <summary>宿主既有单发摘要（仅计划声明）。</summary>
    public static readonly CompactionStageDescriptor LegacySummary = new() {
        Id = "legacy-summary",
        Kind = CompactionStageKind.LegacySummary,
        Scope = CompactionScope.Persisted,
        Order = 200,
        DisplayName = "legacy-summary",
        RequiresModel = true,
        HostExecuted = true,
    };
}

/// <summary>请求级微压缩算子（DSG085）— 包装 <see cref="IMicrocompactService"/>，支持保护钉机械恢复。</summary>
public sealed class MicrocompactStage : IRequestCompactionStage {
    private readonly IMicrocompactService _microcompactService;
    private readonly int _keepRecent;

    /// <summary>构造微压缩算子。</summary>
    /// <param name="microcompactService">微压缩服务。</param>
    /// <param name="keepRecent">保留最近工具结果数量。</param>
    public MicrocompactStage(IMicrocompactService microcompactService, int keepRecent = 5) {
        _microcompactService = microcompactService ?? throw new ArgumentNullException(nameof(microcompactService));
        _keepRecent = keepRecent;
    }

    /// <inheritdoc />
    public CompactionStageDescriptor Descriptor => CompactionPartDescriptors.Microcompact;

    /// <inheritdoc />
    public bool ShouldExecute(CompactionRequestContext context) => context.WorkingMessages.Count > 0;

    /// <inheritdoc />
    public CompactionRequestStageResult Execute(CompactionRequestContext context) {
        ArgumentNullException.ThrowIfNull(context);
        var before = context.WorkingMessages;
        var beforeTokens = _microcompactService.EstimateMessageTokens(before);
        IReadOnlyList<ApiMessage> compacted;
        bool wasCompacted;
        var toolsCleared = 0;
        if (_microcompactService.TryGetTimeBasedCompact(before, out var timeBased)) {
            compacted = timeBased.Messages;
            wasCompacted = true;
            toolsCleared = timeBased.ToolsCleared;
        } else {
            var result = _microcompactService.CompactMessages(before, keepRecent: _keepRecent);
            compacted = result.Messages;
            wasCompacted = result.WasCompacted;
            toolsCleared = result.ToolsCleared;
        }
        if (!wasCompacted) {
            return new CompactionRequestStageResult {
                Applied = false,
                TokensBefore = beforeTokens,
                TokensAfter = beforeTokens,
            };
        }

        var working = compacted.ToList();
        var restored = RestoreProtectedAnchors(before, working, context.Proposal.Preserve);
        var changed = !SameContents(before, working);
        var afterTokens = _microcompactService.EstimateMessageTokens(working);
        context.WorkingMessages = working;
        return new CompactionRequestStageResult {
            Applied = changed,
            TokensBefore = beforeTokens,
            TokensAfter = afterTokens,
            RestoredAnchors = restored,
            Detail = $"tools_cleared={toolsCleared};anchors_restored={restored}",
        };
    }

    private static int RestoreProtectedAnchors(
        IReadOnlyList<ApiMessage> original,
        List<ApiMessage> working,
        IReadOnlyList<string> anchors) {
        if (anchors.Count == 0 || original.Count != working.Count) return 0;
        var restored = 0;
        for (var i = 0; i < original.Count; i++) {
            if (original[i].Role != MessageRole.Tool || working[i].Role != MessageRole.Tool) continue;
            var originalContent = original[i].Content;
            if (string.IsNullOrEmpty(originalContent)) continue;
            if (string.Equals(originalContent, working[i].Content, StringComparison.Ordinal)) continue;
            if (!anchors.Any(anchor => originalContent.Contains(anchor, StringComparison.Ordinal))) continue;
            working[i] = original[i];
            restored++;
        }
        return restored;
    }

    private static bool SameContents(IReadOnlyList<ApiMessage> before, IReadOnlyList<ApiMessage> after) {
        if (before.Count != after.Count) return false;
        for (var i = 0; i < before.Count; i++) {
            if (before[i].Role != after[i].Role
                || !string.Equals(before[i].Content, after[i].Content, StringComparison.Ordinal)) {
                return false;
            }
        }
        return true;
    }
}

/// <summary>MapReduce 分块折叠算子（DSG085）— 适配既有 <see cref="IContextMapFoldService"/>，统一写入管线状态。</summary>
public sealed class ChunkMapReduceStage : IPersistedCompactionStage {
    private readonly IContextMapFoldService _mapFoldService;

    /// <summary>构造 MapReduce 算子。</summary>
    /// <param name="mapFoldService">MapReduce 折叠服务。</param>
    public ChunkMapReduceStage(IContextMapFoldService mapFoldService) {
        _mapFoldService = mapFoldService ?? throw new ArgumentNullException(nameof(mapFoldService));
    }

    /// <inheritdoc />
    public CompactionStageDescriptor Descriptor => CompactionPartDescriptors.ChunkMapReduce;

    /// <inheritdoc />
    public bool ShouldExecute(PersistedCompactionContext context) => _mapFoldService.Mode != ContextMapFoldMode.Legacy;

    /// <inheritdoc />
    public async Task<PersistedCompactionStageResult> ExecuteAsync(
        PersistedCompactionContext context,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(context);
        var outcome = await _mapFoldService.ExecuteAsync(new ContextMapFoldRequest {
            SessionId = context.SessionId,
            TriggerTokens = context.TriggerTokens,
            ContextWindowTokens = context.ContextWindowTokens,
            Trigger = context.Trigger,
            Messages = context.Messages,
            Proposal = context.Proposal,
        }, cancellationToken).ConfigureAwait(false);

        context.State.RootMapId = outcome.RootMapId;
        context.State.ChunkCount = outcome.ChunkCount;
        context.State.MessagesRemoved = outcome.MessagesRemoved;
        context.State.MessagesPreserved = outcome.MessagesPreserved;
        context.State.PostCompactTokens = outcome.PostCompactTokens;
        if (outcome.WindowSwitched) {
            context.State.WindowSwitched = true;
            context.State.FallbackReason = null;
            return new PersistedCompactionStageResult(CompactionStageStatus.Applied, $"rootMapId={outcome.RootMapId};chunks={outcome.ChunkCount}");
        }
        if (outcome.ShadowRecorded) {
            context.State.ShadowRecorded = true;
            return new PersistedCompactionStageResult(CompactionStageStatus.Skipped, "shadow_recorded");
        }
        context.State.FallbackReason = outcome.FallbackReason ?? "map_fold_failed";
        return new PersistedCompactionStageResult(CompactionStageStatus.Failed, context.State.FallbackReason);
    }
}

/// <summary>交接窗口算子（DSG085）— 适配既有 <see cref="IContextHandoffService"/>，统一写入管线状态。</summary>
public sealed class HandoffStage : IPersistedCompactionStage {
    private readonly IContextHandoffService _handoffService;

    /// <summary>构造 Handoff 算子。</summary>
    /// <param name="handoffService">交接服务。</param>
    public HandoffStage(IContextHandoffService handoffService) {
        _handoffService = handoffService ?? throw new ArgumentNullException(nameof(handoffService));
    }

    /// <inheritdoc />
    public CompactionStageDescriptor Descriptor => CompactionPartDescriptors.Handoff;

    /// <inheritdoc />
    public bool ShouldExecute(PersistedCompactionContext context) => _handoffService.Mode != ContextHandoffMode.Legacy;

    /// <inheritdoc />
    public async Task<PersistedCompactionStageResult> ExecuteAsync(
        PersistedCompactionContext context,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(context);
        var outcome = await _handoffService.ExecuteAsync(new ContextHandoffRequest {
            SessionId = context.SessionId,
            TriggerTokens = context.TriggerTokens,
            ContextWindowTokens = context.ContextWindowTokens,
            Trigger = context.Trigger,
            Messages = context.Messages,
            Proposal = context.Proposal,
        }, cancellationToken).ConfigureAwait(false);

        context.State.HandoffId = outcome.HandoffId;
        context.State.HandoffDocument = outcome.CheckpointDocument;
        context.State.MessagesRemoved = outcome.MessagesRemoved;
        context.State.MessagesPreserved = outcome.MessagesPreserved;
        context.State.PostCompactTokens = outcome.PostCompactTokens;
        if (outcome.WindowSwitched) {
            context.State.WindowSwitched = true;
            context.State.FallbackReason = null;
            return new PersistedCompactionStageResult(
                CompactionStageStatus.Applied,
                $"handoffId={outcome.HandoffId};fields={outcome.FieldsComplete}/{ContextHandoffCheckpointResult.FieldsTotal}");
        }
        if (outcome.State == ContextHandoffState.ShadowRecorded) {
            context.State.ShadowRecorded = true;
            return new PersistedCompactionStageResult(CompactionStageStatus.Skipped, "shadow_recorded");
        }
        context.State.FallbackReason = outcome.FallbackReason ?? outcome.State.ToString();
        return new PersistedCompactionStageResult(CompactionStageStatus.Failed, context.State.FallbackReason);
    }
}
