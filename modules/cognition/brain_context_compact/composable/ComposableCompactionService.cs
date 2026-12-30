namespace Core.Context.Compact;

/// <summary>压缩计划目录（DSG085）— 把三种用户策略解析为预设算子链，并可组装请求/持久化管线。</summary>
public static class CompactionPlanCatalog {
    private static readonly IReadOnlyDictionary<CompactionStrategy, CompactionPlanSpec> Plans =
        new Dictionary<CompactionStrategy, CompactionPlanSpec> {
            [CompactionStrategy.ClaudeCode] = new() {
                Id = "claude-code",
                DisplayName = "Claude Code 渐进式压缩",
                Stages = [CompactionPartDescriptors.Microcompact, CompactionPartDescriptors.LegacySummary],
            },
            [CompactionStrategy.MapReduce] = new() {
                Id = "map-reduce",
                DisplayName = "MapReduce 上下文折叠",
                Stages = [CompactionPartDescriptors.Microcompact, CompactionPartDescriptors.ChunkMapReduce],
            },
            [CompactionStrategy.Handoff] = new() {
                Id = "handoff",
                DisplayName = "上下文交接",
                Stages = [CompactionPartDescriptors.Microcompact, CompactionPartDescriptors.Handoff],
            },
        };

    /// <summary>策略对应的预设计划描述。</summary>
    /// <param name="strategy">压缩策略。</param>
    /// <returns>计划描述。</returns>
    public static CompactionPlanSpec ForStrategy(CompactionStrategy strategy) =>
        Plans.TryGetValue(strategy, out var plan) ? plan : Plans[CompactionStrategy.ClaudeCode];

    /// <summary>按预设计划组装请求算子（只为可用依赖创建算子）。</summary>
    /// <param name="strategy">压缩策略。</param>
    /// <param name="microcompactService">微压缩服务；null 时不装配微压缩算子。</param>
    /// <returns>请求算子列表。</returns>
    public static IReadOnlyList<IRequestCompactionStage> BuildRequestStages(
        CompactionStrategy strategy,
        IMicrocompactService? microcompactService) {
        var stages = new List<IRequestCompactionStage>();
        if (microcompactService is null) return stages;
        foreach (var descriptor in ForStrategy(strategy).For(CompactionScope.Request)) {
            if (descriptor.Kind == CompactionStageKind.Microcompact) {
                stages.Add(new MicrocompactStage(microcompactService));
            }
        }
        return stages;
    }

    /// <summary>按策略组装请求级管线。</summary>
    /// <param name="strategy">压缩策略。</param>
    /// <param name="microcompactService">微压缩服务；null 时返回空管线（无变换）。</param>
    /// <returns>请求级管线。</returns>
    public static RequestCompactionPipeline BuildRequestPipeline(
        CompactionStrategy strategy,
        IMicrocompactService? microcompactService) {
        var plan = ForStrategy(strategy);
        return new RequestCompactionPipeline(PlanId.From(plan.Id), BuildRequestStages(strategy, microcompactService));
    }

    /// <summary>按预设计划组装持久化算子（跳过宿主兜底阶段与不可用依赖）。</summary>
    /// <param name="strategy">压缩策略。</param>
    /// <param name="mapFoldService">MapReduce 服务。</param>
    /// <param name="handoffService">Handoff 服务。</param>
    /// <returns>持久化算子列表。</returns>
    public static IReadOnlyList<IPersistedCompactionStage> BuildPersistedStages(
        CompactionStrategy strategy,
        IContextMapFoldService? mapFoldService,
        IContextHandoffService? handoffService) {
        var stages = new List<IPersistedCompactionStage>();
        foreach (var descriptor in ForStrategy(strategy).For(CompactionScope.Persisted)) {
            if (descriptor.HostExecuted) continue;
            if (descriptor.Kind == CompactionStageKind.ChunkMapReduce && mapFoldService is not null)
                stages.Add(new ChunkMapReduceStage(mapFoldService));
            else if (descriptor.Kind == CompactionStageKind.Handoff && handoffService is not null)
                stages.Add(new HandoffStage(handoffService));
        }
        return stages;
    }

    /// <summary>按策略组装持久化管线。</summary>
    /// <param name="strategy">压缩策略。</param>
    /// <param name="mapFoldService">MapReduce 服务。</param>
    /// <param name="handoffService">Handoff 服务。</param>
    /// <returns>持久化管线。</returns>
    public static PersistedCompactionPipeline BuildPersistedPipeline(
        CompactionStrategy strategy,
        IContextMapFoldService? mapFoldService,
        IContextHandoffService? handoffService) {
        var plan = ForStrategy(strategy);
        return new PersistedCompactionPipeline(
            PlanId.From(plan.Id),
            BuildPersistedStages(strategy, mapFoldService, handoffService));
    }
}

/// <summary>组合式持久化压缩请求（DSG085）。</summary>
public sealed class ComposableCompactionRequest {
    /// <summary>本次请求使用的生效策略。</summary>
    public CompactionStrategy Strategy { get; init; } = CompactionStrategy.ClaudeCode;
    /// <summary>会话标识。</summary>
    public required SessionId SessionId { get; init; }
    /// <summary>规范对话历史（不含请求级微压缩）。</summary>
    public IReadOnlyList<ApiMessage> Messages { get; init; } = [];
    /// <summary>触发方式。</summary>
    public CompactTrigger Trigger { get; init; } = CompactTrigger.Auto;
    /// <summary>触发时 token 占用。</summary>
    public int TriggerTokens { get; init; }
    /// <summary>上下文窗口 token。</summary>
    public int ContextWindowTokens { get; init; }
    /// <summary>可选结构化提案。</summary>
    public CompactionProposal Proposal { get; init; } = CompactionProposal.Empty;
}

/// <summary>组合式持久化压缩编排服务（DSG085）。</summary>
public interface IComposableCompactionService {
    /// <summary>按生效策略执行对应的持久化算子链；无持久化算子时返回未变更结果。</summary>
    /// <param name="request">压缩请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>持久化管线结果。</returns>
    Task<PersistedCompactionResult> ExecuteAsync(
        ComposableCompactionRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>组合式持久化压缩编排服务实现（DSG085）— 只做模式裁定、算子装配、诊断与结果透传。</summary>
public sealed class ComposableCompactionService : ServiceEntity, IComposableCompactionService {
    private readonly IContextMapFoldService? _mapFoldService;
    private readonly IContextHandoffService? _handoffService;
    private readonly ILogger<ComposableCompactionService>? _logger;

    /// <summary>初始化组合式压缩编排服务。</summary>
    /// <param name="mapFoldService">MapReduce 折叠服务。</param>
    /// <param name="handoffService">交接服务。</param>
    /// <param name="logger">可选日志记录器。</param>
    public ComposableCompactionService(
        IContextMapFoldService? mapFoldService = null,
        IContextHandoffService? handoffService = null,
        ILogger<ComposableCompactionService>? logger = null) {
        _mapFoldService = mapFoldService;
        _handoffService = handoffService;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<PersistedCompactionResult> ExecuteAsync(
        ComposableCompactionRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        var resolution = CompactionProposalPolicy.ResolveStrategy(request.Strategy, request.Proposal);
        var strategy = resolution.Strategy;
        var plan = CompactionPlanCatalog.ForStrategy(strategy);
        var stages = CompactionPlanCatalog.BuildPersistedStages(strategy, _mapFoldService, _handoffService);
        var warnings = new List<string>();
        if (resolution.Warning is not null) warnings.Add(resolution.Warning);

        if (stages.Count == 0) {
            var empty = new PersistedCompactionState();
            Diag.WriteLine($"[COMPACT-PLAN] plan={plan.Id} trigger={request.Trigger} switched=False succeeded=True reason=host-fallback stages=none");
            return new PersistedCompactionResult {
                PlanId = PlanId.From(plan.Id),
                Succeeded = true,
                Changed = false,
                State = empty,
                Trace = [],
                Warnings = warnings,
            };
        }

        var pipeline = new PersistedCompactionPipeline(PlanId.From(plan.Id), stages);
        var context = new PersistedCompactionContext(
            request.SessionId,
            request.Messages,
            request.Trigger,
            request.TriggerTokens,
            request.ContextWindowTokens,
            request.Proposal);
        var result = await pipeline.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        var trace = result.Trace.Count == 0
            ? "none"
            : string.Join(",", result.Trace.Select(entry => $"{entry.StageId}:{entry.Status}"));
        Diag.WriteLine(
            $"[COMPACT-PLAN] plan={plan.Id} trigger={request.Trigger} switched={result.State.WindowSwitched} " +
            $"succeeded={result.Succeeded} reason={result.FailureReason ?? "-"} stages={trace}");
        if (!result.Succeeded) {
            _logger?.LogWarning(
                "[COMPACT-PLAN] 持久化压缩失败回退 Legacy: plan={PlanId} reason={Reason}",
                PlanId.From(plan.Id),
                result.FailureReason);
        }
        return new PersistedCompactionResult {
            PlanId = result.PlanId,
            Succeeded = result.Succeeded,
            Changed = result.Changed,
            FailureReason = result.FailureReason,
            State = result.State,
            Trace = result.Trace,
            Warnings = warnings,
        };
    }
}
