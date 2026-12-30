namespace Core.Context.Compact;

/// <summary>请求级压缩算子（DSG085）— 同步执行，只修改本次发给模型的消息，不改写规范历史。</summary>
public interface IRequestCompactionStage {
    /// <summary>算子描述。</summary>
    CompactionStageDescriptor Descriptor { get; }
    /// <summary>是否应在本请求执行。</summary>
    /// <param name="context">请求压缩上下文。</param>
    /// <returns>需要执行返回 true。</returns>
    bool ShouldExecute(CompactionRequestContext context);
    /// <summary>执行算子并更新 <see cref="CompactionRequestContext.WorkingMessages"/>。</summary>
    /// <param name="context">请求压缩上下文。</param>
    /// <returns>算子执行结果。</returns>
    CompactionRequestStageResult Execute(CompactionRequestContext context);
}

/// <summary>请求级压缩上下文（DSG085）。</summary>
public sealed class CompactionRequestContext {
    /// <summary>构造请求压缩上下文。</summary>
    /// <param name="sessionId">会话标识。</param>
    /// <param name="dialogue">原始对话消息（不含系统提示词）。</param>
    /// <param name="proposal">可选压缩提案（保护钉来源）。</param>
    public CompactionRequestContext(
        SessionId sessionId,
        IReadOnlyList<ApiMessage> dialogue,
        CompactionProposal? proposal = null) {
        ArgumentNullException.ThrowIfNull(dialogue);
        SessionId = sessionId;
        Dialogue = dialogue;
        Proposal = proposal ?? CompactionProposal.Empty;
        WorkingMessages = dialogue;
    }

    /// <summary>会话标识。</summary>
    public SessionId SessionId { get; }
    /// <summary>原始对话消息（管线回滚基线）。</summary>
    public IReadOnlyList<ApiMessage> Dialogue { get; }
    /// <summary>压缩提案（可为空提案）。</summary>
    public CompactionProposal Proposal { get; }
    /// <summary>当前工作消息，算子读取并写回。</summary>
    public IReadOnlyList<ApiMessage> WorkingMessages { get; set; }
}

/// <summary>请求级算子执行结果。</summary>
public sealed record CompactionRequestStageResult {
    /// <summary>是否改变了请求消息内容。</summary>
    public required bool Applied { get; init; }
    /// <summary>执行前估算 token。</summary>
    public int TokensBefore { get; init; }
    /// <summary>执行后估算 token。</summary>
    public int TokensAfter { get; init; }
    /// <summary>机械恢复的保护钉条数。</summary>
    public int RestoredAnchors { get; init; }
    /// <summary>补充说明。</summary>
    public string? Detail { get; init; }

    /// <summary>未改变结果。</summary>
    /// <param name="detail">可选说明。</param>
    /// <returns>结果。</returns>
    public static CompactionRequestStageResult Unchanged(string? detail = null) => new() { Applied = false, Detail = detail };
}

/// <summary>请求级管线执行结果。</summary>
public sealed class CompactionRequestResult {
    /// <summary>最终用于本次模型请求的对话消息（失败时为原始消息）。</summary>
    public required IReadOnlyList<ApiMessage> Messages { get; init; }
    /// <summary>是否成功完成（含全部跳过）。</summary>
    public required bool Succeeded { get; init; }
    /// <summary>请求消息是否实际改变。</summary>
    public required bool Changed { get; init; }
    /// <summary>失败原因；成功为 null。</summary>
    public string? FailureReason { get; init; }
    /// <summary>算子追踪。</summary>
    public required IReadOnlyList<CompactionStageTraceEntry> Trace { get; init; }
}

/// <summary>请求级压缩管线（DSG085）— 顺序执行请求算子，任一算子异常或破坏结构则整体回滚。</summary>
public sealed class RequestCompactionPipeline {
    private readonly IReadOnlyList<IRequestCompactionStage> _stages;

    /// <summary>构造请求级管线。</summary>
    /// <param name="planId">计划标识。</param>
    /// <param name="stages">请求算子集合（按 Descriptor.Order 排序执行）。</param>
    public RequestCompactionPipeline(PlanId planId, IEnumerable<IRequestCompactionStage> stages) {
        if (planId.IsEmpty)
            throw new ArgumentException("计划标识不能为空", nameof(planId));
        ArgumentNullException.ThrowIfNull(stages);
        PlanId = planId;
        var ordered = stages.OrderBy(stage => stage.Descriptor.Order).ToList();
        foreach (var stage in ordered) {
            if (stage.Descriptor.Scope != CompactionScope.Request)
                throw new InvalidOperationException($"请求管线只能装配 Request 算子: {stage.Descriptor.Id}");
        }
        var duplicate = ordered.GroupBy(stage => stage.Descriptor.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException($"请求管线存在重复算子: {duplicate.Key}");
        _stages = ordered;
    }

    /// <summary>计划标识。</summary>
    public PlanId PlanId { get; }

    /// <summary>执行请求算子链。</summary>
    /// <param name="context">请求压缩上下文。</param>
    /// <returns>执行结果；失败时 Messages 为原始消息。</returns>
    public CompactionRequestResult Execute(CompactionRequestContext context) {
        ArgumentNullException.ThrowIfNull(context);
        var run = new RequestRunState(context.WorkingMessages.ToArray());
        foreach (var stage in _stages) {
            var failure = RunStage(stage, context, run);
            if (failure is null) continue;
            context.WorkingMessages = run.Initial.ToList();
            return new CompactionRequestResult {
                Messages = run.Initial,
                Succeeded = false,
                Changed = false,
                FailureReason = failure,
                Trace = run.Trace,
            };
        }
        context.WorkingMessages = run.Working;
        return new CompactionRequestResult {
            Messages = run.Working,
            Succeeded = true,
            Changed = !CompactionInvariants.SameRequestContents(run.Initial, run.Working),
            Trace = run.Trace,
        };
    }

    private static string? RunStage(IRequestCompactionStage stage, CompactionRequestContext context, RequestRunState run) {
        context.WorkingMessages = run.Working;
        if (!stage.ShouldExecute(context)) {
            run.Trace.Add(new CompactionStageTraceEntry {
                StageId = StageId.From(stage.Descriptor.Id),
                Status = CompactionStageStatus.Skipped,
            });
            return null;
        }
        try {
            var result = stage.Execute(context);
            var next = context.WorkingMessages.ToArray();
            if (result.Applied) {
                run.AppliedKinds.Add(stage.Descriptor.Kind);
                if (run.AppliedKinds.All(kind => kind == CompactionStageKind.Microcompact)
                    && !CompactionInvariants.ValidateMicrocompactShape(run.Initial, next, out var shapeError)) {
                    run.Trace.Add(FailedTrace(stage, result, shapeError));
                    return shapeError;
                }
            }
            run.Working = next.ToList();
            run.Trace.Add(new CompactionStageTraceEntry {
                StageId = StageId.From(stage.Descriptor.Id),
                Status = result.Applied ? CompactionStageStatus.Applied : CompactionStageStatus.Skipped,
                TokensBefore = result.TokensBefore,
                TokensAfter = result.TokensAfter,
                RestoredAnchors = result.RestoredAnchors,
                Detail = result.Detail,
            });
            return null;
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            var reason = $"{stage.Descriptor.Id}: {ex.GetType().Name}: {ex.Message}";
            run.Trace.Add(new CompactionStageTraceEntry {
                StageId = StageId.From(stage.Descriptor.Id),
                Status = CompactionStageStatus.Failed,
                Detail = reason,
            });
            return reason;
        }
    }

    private static CompactionStageTraceEntry FailedTrace(
        IRequestCompactionStage stage,
        CompactionRequestStageResult result,
        string? detail) => new() {
            StageId = StageId.From(stage.Descriptor.Id),
            Status = CompactionStageStatus.Failed,
            TokensBefore = result.TokensBefore,
            TokensAfter = result.TokensAfter,
            RestoredAnchors = result.RestoredAnchors,
            Detail = detail,
        };

    private sealed class RequestRunState {
        /// <summary>初始化执行状态。</summary>
        /// <param name="initial">原始消息快照。</param>
        public RequestRunState(IReadOnlyList<ApiMessage> initial) {
            Initial = initial;
            Working = initial.ToList();
        }
        /// <summary>原始消息快照（回滚基线）。</summary>
        public IReadOnlyList<ApiMessage> Initial { get; }
        /// <summary>当前工作消息。</summary>
        public List<ApiMessage> Working { get; set; }
        /// <summary>算子追踪。</summary>
        public List<CompactionStageTraceEntry> Trace { get; } = [];
        /// <summary>已生效算子种类。</summary>
        public List<CompactionStageKind> AppliedKinds { get; } = [];
    }
}
