namespace Tools.Handlers;

/// <summary>删除作业外层状态 — 只有 Ask 能把作业推进到 Approved。</summary>
internal enum DeletionJobState {
    Draft,
    Evaluated,
    Preview,
    AwaitingApproval,
    AwaitingSelfConfirm,
    Approved,
    Executing,
    Verified,
    Partial,
    Failed,
    Rejected,
    Cancelled,
    Expired,
}

/// <summary>执行子状态 — 只允许在 Executing 时选择一种执行策略。</summary>
internal enum DeletionExecutionState {
    None,
    SoftDelete,
    Physical,
    BuildArtifact,
}

/// <summary>删除通道 — 状态机可区分结构化工具、shell 与 PowerShell。</summary>
internal enum DeletionChannel {
    DeletePath,
    FileDelete,
    Shell,
    PowerShell,
}

/// <summary>审批来源 — 区分人类 Ask、AI 主管、主管不可用回落与自确认。</summary>
internal enum DeletionApprovalKind {
    None,
    Human,
    Supervisor,
    SupervisorUnavailable,
    SelfFingerprint,
}

/// <summary>拒绝原因 — 硬闸、策略、人类拒绝、主管拒绝、取消、过期与执行失败。</summary>
internal enum DeletionRejectionKind {
    None,
    HardGate,
    Policy,
    HumanRejected,
    SupervisorRejected,
    Cancelled,
    Expired,
    ExecutionFailed,
}

/// <summary>删除作业状态机语义操作 — 每条边只由操作查询迁移表（ADR 0040 / 0215）。</summary>
internal enum DeletionJobOperation {
    /// <summary>完成枚举/评估。</summary>
    Evaluate,

    /// <summary>进入只读预览（dry_run 或主管要求先看事实）。</summary>
    Preview,

    /// <summary>请求人类或主管授权。</summary>
    RequestApproval,

    /// <summary>Bypass/Unattended 首次调用，等待自确认指纹。</summary>
    RequestSelfConfirm,

    /// <summary>审批通过。</summary>
    Approve,

    /// <summary>开始执行（执行子状态由 <see cref="DeletionJob.MarkExecuting"/> 校验）。</summary>
    Execute,

    /// <summary>执行完成且校验通过。</summary>
    Verify,

    /// <summary>执行部分成功/有残留。</summary>
    Partial,

    /// <summary>执行失败。</summary>
    Fail,

    /// <summary>评估或审批阶段拒绝。</summary>
    Reject,

    /// <summary>回退到只读预览（ADR 0215 Backtrack）。</summary>
    BackToPreview,

    /// <summary>取消作业。</summary>
    Cancel,

    /// <summary>授权超时。</summary>
    Expire,
}

/// <summary>删除作业迁移键 — 显式命名，禁止元组裸传（ADR 0040）。</summary>
/// <param name="From">迁移前状态。</param>
/// <param name="Operation">语义操作。</param>
internal readonly record struct DeletionJobTransitionKey(DeletionJobState From, DeletionJobOperation Operation);

/// <summary>一次成功迁移的轨迹记录（状态可观察、边有调用者，ADR 0215）。</summary>
/// <param name="From">迁移前状态。</param>
/// <param name="Operation">触发迁移的操作。</param>
/// <param name="To">迁移后状态。</param>
/// <param name="Reason">操作原因（可选）。</param>
/// <param name="At">迁移时间（UTC）。</param>
internal sealed record DeletionJobTransition(
    DeletionJobState From,
    DeletionJobOperation Operation,
    DeletionJobState To,
    string? Reason,
    DateTimeOffset At);

/// <summary>删除作业 — 显式状态机：所有迁移走单一事件表 <see cref="TransitionTable"/>（ADR 0040 / 0215 / 0228）。</summary>
internal sealed class DeletionJob {
    private static readonly FrozenDictionary<DeletionJobTransitionKey, DeletionJobState> TransitionTable = BuildTransitionTable();
    private static readonly FrozenDictionary<DeletionJobState, FrozenSet<DeletionJobState>> ReachableStates = BuildReachableStates();
    private readonly List<DeletionJobTransition> _history = [];

    private static DeletionJobTransitionKey Key(DeletionJobState from, DeletionJobOperation operation) => new(from, operation);

    private static FrozenDictionary<DeletionJobTransitionKey, DeletionJobState> BuildTransitionTable() {
        var table = new Dictionary<DeletionJobTransitionKey, DeletionJobState> {
            [Key(DeletionJobState.Draft, DeletionJobOperation.Evaluate)] = DeletionJobState.Evaluated,
            [Key(DeletionJobState.Draft, DeletionJobOperation.Cancel)] = DeletionJobState.Cancelled,
            [Key(DeletionJobState.Evaluated, DeletionJobOperation.Preview)] = DeletionJobState.Preview,
            [Key(DeletionJobState.Evaluated, DeletionJobOperation.RequestApproval)] = DeletionJobState.AwaitingApproval,
            [Key(DeletionJobState.Evaluated, DeletionJobOperation.RequestSelfConfirm)] = DeletionJobState.AwaitingSelfConfirm,
            [Key(DeletionJobState.Evaluated, DeletionJobOperation.Reject)] = DeletionJobState.Rejected,
            [Key(DeletionJobState.Evaluated, DeletionJobOperation.Cancel)] = DeletionJobState.Cancelled,
            [Key(DeletionJobState.Preview, DeletionJobOperation.RequestApproval)] = DeletionJobState.AwaitingApproval,
            [Key(DeletionJobState.Preview, DeletionJobOperation.Cancel)] = DeletionJobState.Cancelled,
            [Key(DeletionJobState.AwaitingApproval, DeletionJobOperation.Approve)] = DeletionJobState.Approved,
            [Key(DeletionJobState.AwaitingApproval, DeletionJobOperation.BackToPreview)] = DeletionJobState.Preview,
            [Key(DeletionJobState.AwaitingApproval, DeletionJobOperation.Reject)] = DeletionJobState.Rejected,
            [Key(DeletionJobState.AwaitingApproval, DeletionJobOperation.Cancel)] = DeletionJobState.Cancelled,
            [Key(DeletionJobState.AwaitingApproval, DeletionJobOperation.Expire)] = DeletionJobState.Expired,
            [Key(DeletionJobState.AwaitingSelfConfirm, DeletionJobOperation.Approve)] = DeletionJobState.Approved,
            [Key(DeletionJobState.AwaitingSelfConfirm, DeletionJobOperation.BackToPreview)] = DeletionJobState.Preview,
            [Key(DeletionJobState.AwaitingSelfConfirm, DeletionJobOperation.Cancel)] = DeletionJobState.Cancelled,
            [Key(DeletionJobState.Approved, DeletionJobOperation.Execute)] = DeletionJobState.Executing,
            [Key(DeletionJobState.Approved, DeletionJobOperation.Cancel)] = DeletionJobState.Cancelled,
            [Key(DeletionJobState.Executing, DeletionJobOperation.Verify)] = DeletionJobState.Verified,
            [Key(DeletionJobState.Executing, DeletionJobOperation.Partial)] = DeletionJobState.Partial,
            [Key(DeletionJobState.Executing, DeletionJobOperation.Fail)] = DeletionJobState.Failed,
            [Key(DeletionJobState.Rejected, DeletionJobOperation.BackToPreview)] = DeletionJobState.Preview,
            [Key(DeletionJobState.Rejected, DeletionJobOperation.Cancel)] = DeletionJobState.Cancelled,
        };
        return table.ToFrozenDictionary();
    }

    private static FrozenDictionary<DeletionJobState, FrozenSet<DeletionJobState>> BuildReachableStates() => TransitionTable
        .GroupBy(static pair => pair.Key.From)
        .ToDictionary(static group => group.Key, static group => group.Select(static pair => pair.Value).ToFrozenSet())
        .ToFrozenDictionary();

    private static DeletionJobState TargetStateOf(DeletionJobOperation operation) => operation switch {
        DeletionJobOperation.Evaluate => DeletionJobState.Evaluated,
        DeletionJobOperation.Preview or DeletionJobOperation.BackToPreview => DeletionJobState.Preview,
        DeletionJobOperation.RequestApproval => DeletionJobState.AwaitingApproval,
        DeletionJobOperation.RequestSelfConfirm => DeletionJobState.AwaitingSelfConfirm,
        DeletionJobOperation.Approve => DeletionJobState.Approved,
        DeletionJobOperation.Execute => DeletionJobState.Executing,
        DeletionJobOperation.Verify => DeletionJobState.Verified,
        DeletionJobOperation.Partial => DeletionJobState.Partial,
        DeletionJobOperation.Fail => DeletionJobState.Failed,
        DeletionJobOperation.Reject => DeletionJobState.Rejected,
        DeletionJobOperation.Cancel => DeletionJobState.Cancelled,
        DeletionJobOperation.Expire => DeletionJobState.Expired,
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "未知删除作业操作"),
    };

    /// <summary>作业 ID（写入结果/日志，便于关联审计）。</summary>
    public string JobId { get; } = "del-" + Guid.NewGuid().ToString("N")[..12];

    /// <summary>不可变删除计划（枚举结果固化）。</summary>
    public DeletionPlan Plan { get; }

    /// <summary>是否只读预览。</summary>
    public bool DryRun { get; }

    /// <summary>是否编译产物。</summary>
    public bool IsBuildArtifact { get; }

    /// <summary>外层状态。</summary>
    public DeletionJobState State { get; private set; } = DeletionJobState.Draft;

    /// <summary>创建通道。</summary>
    public DeletionChannel Channel { get; }

    /// <summary>当前/最近审批来源。</summary>
    public DeletionApprovalKind ApprovalKind { get; private set; }

    /// <summary>拒绝/终止原因分类。</summary>
    public DeletionRejectionKind RejectionKind { get; private set; }


    /// <summary>执行子状态。</summary>
    public DeletionExecutionState ExecutionState { get; private set; } = DeletionExecutionState.None;

    /// <summary>拒绝/失败原因。</summary>
    public string? Reason { get; private set; }

    /// <summary>成功迁移轨迹（按发生顺序）。</summary>
    public IReadOnlyList<DeletionJobTransition> History => _history;

    /// <summary>可读状态轨迹，例如 <c>Draft -> Evaluated -> AwaitingApproval</c>。</summary>
    public string StateTrail => _history.Count == 0
        ? State.ToString()
        : $"{DeletionJobState.Draft} -> {string.Join(" -> ", _history.Select(static item => item.To))}";

    private DeletionJob(DeletionPlan plan, bool dryRun, bool isBuildArtifact, DeletionChannel channel) {
        Plan = plan;
        DryRun = dryRun;
        IsBuildArtifact = isBuildArtifact;
        Channel = channel;
    }

    /// <summary>创建作业。</summary>
    public static DeletionJob Create(
        DeletionPlan plan, bool dryRun, bool isBuildArtifact, DeletionChannel channel = DeletionChannel.DeletePath) =>
        new(plan, dryRun, isBuildArtifact, channel);

    /// <summary>进入 Evaluated；阶段一评估子状态直接标记 Gated（纯函数管道已在调用方执行）。</summary>
    public void MarkEvaluated() => Apply(DeletionJobOperation.Evaluate);

    /// <summary>进入只读预览终态；reason 记录预览原因（dry_run / 主管要求先看事实）。</summary>
    /// <param name="reason">预览原因（可选）。</param>
    public void MarkPreview(string? reason = null) {
        Apply(DeletionJobOperation.Preview, reason);
        Reason = reason;
        ApprovalKind = DeletionApprovalKind.None;
        RejectionKind = DeletionRejectionKind.None;
    }

    /// <summary>等待人类授权。</summary>
    /// <param name="reason">等待授权原因。</param>
    /// <param name="approvalKind">审批来源（默认 None）。</param>
    public void MarkAwaitingApproval(string reason, DeletionApprovalKind approvalKind = DeletionApprovalKind.None) {
        Apply(DeletionJobOperation.RequestApproval, reason);
        Reason = reason;
        ApprovalKind = approvalKind;
    }

    /// <summary>人类授权通过（或 AI 主管 + Bypass 自确认指纹通过）。</summary>
    public void MarkApproved() => Apply(DeletionJobOperation.Approve);

    /// <summary>Bypass/Unattended 首次调用 — 等待自确认指纹。</summary>
    public void MarkAwaitingSelfConfirm() {
        Apply(DeletionJobOperation.RequestSelfConfirm);
        ApprovalKind = DeletionApprovalKind.SelfFingerprint;
    }

    /// <summary>开始执行，唯一允许调用文件系统删除的状态。</summary>
    /// <param name="execution">执行策略；不能为 None。</param>
    public void MarkExecuting(DeletionExecutionState execution) {
        if (execution == DeletionExecutionState.None) {
            throw new InvalidOperationException($"[DELETION-JOB] {JobId}: 执行状态不能为 None");
        }
        Apply(DeletionJobOperation.Execute, $"执行策略 {execution}");
        ExecutionState = execution;
    }

    /// <summary>执行并校验完成。</summary>
    public void MarkVerified() => Apply(DeletionJobOperation.Verify);

    /// <summary>执行有残留/部分失败。</summary>
    /// <param name="reason">部分失败/残留原因。</param>
    public void MarkPartial(string reason) {
        Apply(DeletionJobOperation.Partial, reason);
        Reason = reason;
    }

    /// <summary>执行异常。</summary>
    /// <param name="reason">失败原因。</param>
    public void MarkFailed(string reason) {
        Apply(DeletionJobOperation.Fail, reason);
        Reason = reason;
        RejectionKind = DeletionRejectionKind.ExecutionFailed;
    }

    /// <summary>评估阶段拒绝。</summary>
    /// <param name="reason">拒绝原因。</param>
    /// <param name="rejectionKind">拒绝分类（默认 HardGate）。</param>
    public void MarkRejected(string reason, DeletionRejectionKind rejectionKind = DeletionRejectionKind.HardGate) {
        Apply(DeletionJobOperation.Reject, reason);
        Reason = reason;
        RejectionKind = rejectionKind;
    }

    /// <summary>回退到只读预览 — 批准前/拒绝后均可重新查看事实（ADR 0215 Backtrack）。</summary>
    /// <param name="reason">回退原因。</param>
    public void MarkBackToPreview(string reason) {
        Apply(DeletionJobOperation.BackToPreview, reason);
        Reason = reason;
    }

    /// <summary>取消作业 — 执行前的非终态可中断；执行取消由 Executing/Partial 报告残留。</summary>
    /// <param name="reason">取消原因。</param>
    public void MarkCancelled(string reason) {
        Apply(DeletionJobOperation.Cancel, reason);
        Reason = reason;
        RejectionKind = DeletionRejectionKind.Cancelled;
    }

    /// <summary>等待授权超时（阶段二 ticket TTL）。</summary>
    /// <param name="reason">超时原因。</param>
    public void MarkExpired(string reason) {
        Apply(DeletionJobOperation.Expire, reason);
        Reason = reason;
        RejectionKind = DeletionRejectionKind.Expired;
    }

    /// <summary>当前状态是否允许迁移到目标状态（由事件表推导，兼容既有查询）。</summary>
    /// <param name="next">目标状态。</param>
    /// <returns>允许返回 true。</returns>
    internal bool CanTransitTo(DeletionJobState next) =>
        ReachableStates.TryGetValue(State, out var reachable) && reachable.Contains(next);

    /// <summary>统一迁移入口：按 (State, Operation) 查询事件表，非法边抛出含轨迹的诊断。</summary>
    /// <param name="operation">语义操作。</param>
    /// <param name="reason">迁移原因（可选）。</param>
    private void Apply(DeletionJobOperation operation, string? reason = null) {
        var from = State;
        if (!TransitionTable.TryGetValue(new DeletionJobTransitionKey(from, operation), out var next)) {
            throw new InvalidOperationException(
                $"[DELETION-JOB] {JobId}: 状态 {from} 不能进入 {TargetStateOf(operation)}（非法状态迁移，操作 {operation}，{Reason ?? "无原因"}；轨迹 {StateTrail}）");
        }
        State = next;
        _history.Add(new DeletionJobTransition(from, operation, next, reason, DateTimeOffset.UtcNow));
    }
}

/// <summary>删除计划 — 枚举阶段固化的对象列表（执行阶段不再重新解析路径）。</summary>
internal sealed record DeletionPlan {
    /// <summary>目标路径。</summary>
    public required string Target { get; init; }

    /// <summary>目标是否目录。</summary>
    public required bool IsDirectory { get; init; }

    /// <summary>待删文件（路径 + 大小）。</summary>
    public required IReadOnlyList<PlannedFile> Files { get; init; }

    /// <summary>待删目录（从深到浅执行）。</summary>
    public required IReadOnlyList<string> Directories { get; init; }

    /// <summary>总字节。</summary>
    public required long TotalBytes { get; init; }

    /// <summary>最大单文件字节。</summary>
    public required long MaxFileBytes { get; init; }

    /// <summary>ReparsePoint 命中数。</summary>
    public required int ReparsePointCount { get; init; }

    /// <summary>枚举是否不完整。</summary>
    public required bool IsIncomplete { get; init; }

    /// <summary>排序路径列表的 SHA256 指纹。</summary>
    public required string Fingerprint { get; init; }

    /// <summary>计划错误（非空表示不能删除）。</summary>
    public string? Error { get; init; }
}

/// <summary>待删文件条目。</summary>
internal sealed record PlannedFile(string Path, long Length);