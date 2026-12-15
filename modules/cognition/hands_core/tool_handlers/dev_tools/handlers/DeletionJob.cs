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

/// <summary>删除作业 — 把删除从多段 if 收敛成显式状态机；评估子状态已并入 Evaluated。</summary>
internal sealed class DeletionJob {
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
    public void MarkEvaluated() {
        Require(DeletionJobState.Draft);
        State = DeletionJobState.Evaluated;

    }

    /// <summary>进入只读预览终态；reason 记录预览原因（dry_run / 主管要求先看事实）。</summary>
    public void MarkPreview(string? reason = null) {
        Require(DeletionJobState.Evaluated);
        Reason = reason;
        ApprovalKind = DeletionApprovalKind.None;
        RejectionKind = DeletionRejectionKind.None;
        State = DeletionJobState.Preview;
    }

    /// <summary>等待人类授权。</summary>
    public void MarkAwaitingApproval(string reason, DeletionApprovalKind approvalKind = DeletionApprovalKind.None) {
        if (State is not (DeletionJobState.Evaluated or DeletionJobState.Preview)) {
            throw new InvalidOperationException($"[DELETION-JOB] {JobId}: 状态 {State} 不能进入 AwaitingApproval");
        }
        Reason = reason;
        ApprovalKind = approvalKind;
        State = DeletionJobState.AwaitingApproval;
    }

    /// <summary>人类授权通过（或 AI 主管 + Bypass 自确认指纹通过）。</summary>
    public void MarkApproved() {
        if (State is not (DeletionJobState.AwaitingApproval or DeletionJobState.AwaitingSelfConfirm)) {
            throw new InvalidOperationException($"[DELETION-JOB] {JobId}: 状态 {State} 不能进入 Approved");
        }
        State = DeletionJobState.Approved;
    }

    /// <summary>Bypass/Unattended 首次调用 — 等待自确认指纹。</summary>
    public void MarkAwaitingSelfConfirm() {
        Require(DeletionJobState.Evaluated);
        ApprovalKind = DeletionApprovalKind.SelfFingerprint;
        State = DeletionJobState.AwaitingSelfConfirm;
    }

    /// <summary>开始执行，唯一允许调用文件系统删除的状态。</summary>
    public void MarkExecuting(DeletionExecutionState execution) {
        Require(DeletionJobState.Approved);
        if (execution == DeletionExecutionState.None) {
            throw new InvalidOperationException($"[DELETION-JOB] {JobId}: 执行状态不能为 None");
        }
        ExecutionState = execution;
        State = DeletionJobState.Executing;
    }

    /// <summary>执行并校验完成。</summary>
    public void MarkVerified() {
        Require(DeletionJobState.Executing);
        State = DeletionJobState.Verified;
    }

    /// <summary>执行有残留/部分失败。</summary>
    public void MarkPartial(string reason) {
        Require(DeletionJobState.Executing);
        Reason = reason;
        State = DeletionJobState.Partial;
    }

    /// <summary>执行异常。</summary>
    public void MarkFailed(string reason) {
        Require(DeletionJobState.Executing);
        Reason = reason;
        RejectionKind = DeletionRejectionKind.ExecutionFailed;
        State = DeletionJobState.Failed;
    }

    /// <summary>评估阶段拒绝。</summary>
    public void MarkRejected(string reason, DeletionRejectionKind rejectionKind = DeletionRejectionKind.HardGate) {
        if (State is not (DeletionJobState.Evaluated or DeletionJobState.AwaitingApproval))
            throw new InvalidOperationException($"[DELETION-JOB] {JobId}: 状态 {State} 不能进入 Rejected");
        Reason = reason;
        RejectionKind = rejectionKind;
        State = DeletionJobState.Rejected;
    }

    /// <summary>回退到只读预览 — 批准前/拒绝后均可重新查看事实（ADR 0215 Backtrack）。</summary>
    public void MarkBackToPreview(string reason) {
        if (State is not (DeletionJobState.AwaitingApproval or DeletionJobState.AwaitingSelfConfirm or DeletionJobState.Rejected)) {
            throw new InvalidOperationException($"[DELETION-JOB] {JobId}: 状态 {State} 不能回退到 Preview");
        }
        Reason = reason;
        State = DeletionJobState.Preview;
    }

    /// <summary>取消作业 — 执行前的非终态可中断；执行取消由 Executing/Partial 报告残留。</summary>
    public void MarkCancelled(string reason) {
        if (State is DeletionJobState.Executing or DeletionJobState.Verified
            or DeletionJobState.Partial or DeletionJobState.Failed
            or DeletionJobState.Cancelled or DeletionJobState.Expired) {
            throw new InvalidOperationException($"[DELETION-JOB] {JobId}: 状态 {State} 不能取消");
        }
        Reason = reason;
        RejectionKind = DeletionRejectionKind.Cancelled;
        State = DeletionJobState.Cancelled;
    }

    /// <summary>等待授权超时（阶段二 ticket TTL）。</summary>
    public void MarkExpired(string reason) {
        Require(DeletionJobState.AwaitingApproval);
        Reason = reason;
        RejectionKind = DeletionRejectionKind.Expired;
        State = DeletionJobState.Expired;
    }

    private void Require(DeletionJobState expected) {
        if (State != expected) {
            throw new InvalidOperationException(
                $"[DELETION-JOB] {JobId}: 非法状态迁移 {State} → 期望 {expected}（{Reason}）");
        }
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