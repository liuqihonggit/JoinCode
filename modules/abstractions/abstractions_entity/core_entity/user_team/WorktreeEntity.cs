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

    /// <summary>获取全局唯一 Worktree 注册器 — 仅维护状态次级索引，解析入口统一走 <see cref="EntityResolver"/>。</summary>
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
        Registry.Add(ObjectId, this);
    }

    /// <inheritdoc/>
    public override void Dispose() {
        Registry.Remove(ObjectId);
        base.Dispose();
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

/// <summary>Worktree 规范记录注册器 — 仅提供按状态的次级索引视图，不作为独立解析入口。</summary>
public sealed class WorktreeEntityRegistry : MapRegistry<ObjectId, WorktreeEntity> {
    private readonly SecondaryIndex<ObjectId, WorktreeEntity, WorktreeEntityStatus> _byStatus;

    /// <summary>构造 WorktreeEntityRegistry，初始化次级索引</summary>
    public WorktreeEntityRegistry() {
        _byStatus = CreateIndex(w => w.Status);
    }

    internal void Add(ObjectId id, WorktreeEntity worktree) => AddCore(id, worktree);
    internal bool Remove(ObjectId id) => RemoveCore(id);

    /// <summary>状态转换 — 更新 WorktreeEntity.Status 并同步次级索引</summary>
    public void TransitionStatus(ObjectId id, WorktreeEntityStatus newState) {
        var entity = Get(id);
        if (entity is null) return;
        var oldState = entity.Status;
        if (oldState == newState) return;
        entity.Status = newState;
        Reindex(_byStatus, id, oldState, newState);
    }

    /// <summary>获取处于活跃状态的 worktree 实体列表（O(1) 索引查找）。</summary>
    public IEnumerable<WorktreeEntity> GetActive() => _byStatus.GetValues(WorktreeEntityStatus.Active, AsDictionary());
    /// <summary>获取处于过期状态的 worktree 实体列表（O(1) 索引查找）。</summary>
    public IEnumerable<WorktreeEntity> GetStale() => _byStatus.GetValues(WorktreeEntityStatus.Stale, AsDictionary());
}
