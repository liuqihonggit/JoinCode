namespace JoinCode.Abstractions.Entity;

/// <summary>
/// 代码仓库实体 — 派生自 Entity，代码索引仓库管理
/// </summary>
public sealed class RepoEntity : Entity {
    /// <summary>获取或设置代码仓库路径。</summary>
    public string? RepoPath { get; init; }
    /// <summary>获取或设置仓库执行状态。</summary>
    public TaskExecutionStatus Status { get; set; } = TaskExecutionStatus.Pending;

    /// <summary>获取代码仓库实体注册表。</summary>
    public static RepoEntityRegistry Registry { get; } = new();

    /// <summary>
    /// 构造代码仓库实体。
    /// </summary>
    /// <param name="repoPath">仓库路径。</param>
    /// <param name="displayName">显示名称。</param>
    /// <param name="sessionId">会话 ID。</param>
    public RepoEntity(string? repoPath = null, string? displayName = null, ObjectId sessionId = default)
        : base(ObjectType.Repo, sessionId, displayName ?? repoPath) {
        RepoPath = repoPath;
        Registry.Add(ObjectId, this);
    }

    /// <summary>释放资源。</summary>
    public override void Dispose() {
        Registry.Remove(ObjectId);
        base.Dispose();
    }
}
