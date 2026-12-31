namespace JoinCode.Abstractions.Entity;

/// <summary>
/// Git Worktree 规范记录 — 以继承自 <see cref="Entity"/> 的 <see cref="ObjectId"/> 作为跨边界唯一标识，
/// 创建时由强类型值一次性校验并持有路径、分支、提交摘要；内部调用方按 <see cref="ObjectId"/> 解析，不再反复解析字符串。
/// 超时自动清理，避免遗忘的 worktree 占用磁盘。
/// </summary>
public sealed class WorktreeEntity : Entity {
    /// <summary>获取 worktree 规范化路径。</summary>
    public DirectoryPath WorktreePath { get; }
    /// <summary>获取所属 Git 根目录。</summary>
    public DirectoryPath GitRootPath { get; }
    /// <summary>获取创建 worktree 前的原始工作目录。</summary>
    public DirectoryPath OriginalCwd { get; }
    /// <summary>获取 worktree 分支名称。</summary>
    public GitBranchName? BranchName { get; }
    /// <summary>获取基准提交摘要（未记录时为空）。</summary>
    public CommitSha? BaseCommitSha { get; }
    /// <summary>获取创建 worktree 前的原始分支（分离 HEAD 或非法分支文本时为空）。</summary>
    public GitBranchName? OriginalBranch { get; }
    /// <summary>获取或设置关联代理标识。</summary>
    public ObjectId? AgentObjectId { get; init; }
    /// <summary>获取或设置 worktree 状态。</summary>
    public WorktreeEntityStatus Status { get; set; } = WorktreeEntityStatus.Active;

    /// <summary>获取全局唯一 Worktree 注册器 — 查询视图委托 <see cref="EntityResolver"/>，不重复保存对象映射。</summary>
    public static WorktreeEntityRegistry Registry { get; } = new();

    /// <summary>构造 worktree 规范记录 — 入参全部为已校验强类型值，构造阶段不重复解析字符串。</summary>
    public WorktreeEntity(
        DirectoryPath worktreePath,
        DirectoryPath gitRootPath,
        DirectoryPath originalCwd,
        GitBranchName? branchName = null,
        CommitSha? baseCommitSha = null,
        GitBranchName? originalBranch = null,
        ObjectId? agentObjectId = default,
        string? displayName = null,
        ObjectId sessionId = default)
        : base(ObjectType.Worktree, sessionId, displayName ?? worktreePath.Value) {
        WorktreePath = worktreePath;
        GitRootPath = gitRootPath;
        OriginalCwd = originalCwd;
        BranchName = branchName;
        BaseCommitSha = baseCommitSha;
        OriginalBranch = originalBranch;
        AgentObjectId = agentObjectId;
    }
}

/// <summary>
/// Worktree 状态
/// </summary>
public enum WorktreeEntityStatus {
    [EnumValue("active")] Active,
    [EnumValue("stale")] Stale,
    [EnumValue("removed")] Removed,
}

/// <summary>Worktree 规范记录注册器 — 基于统一身份映射的查询视图，不作为独立解析入口。</summary>
public sealed class WorktreeEntityRegistry : EntityRegistryView<WorktreeEntity> {
    /// <summary>状态转换 — 更新 WorktreeEntity.Status。</summary>
    public void TransitionStatus(ObjectId id, WorktreeEntityStatus newState) {
        var entity = Get(id);
        if (entity is null) return;
        entity.Status = newState;
    }

    /// <summary>获取处于活跃状态的 worktree 实体列表。</summary>
    public IEnumerable<WorktreeEntity> GetActive() => Where(w => w.Status == WorktreeEntityStatus.Active);
    /// <summary>获取处于过期状态的 worktree 实体列表。</summary>
    public IEnumerable<WorktreeEntity> GetStale() => Where(w => w.Status == WorktreeEntityStatus.Stale);
}
