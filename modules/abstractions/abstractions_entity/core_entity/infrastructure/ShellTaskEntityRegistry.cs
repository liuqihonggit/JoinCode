namespace JoinCode.Abstractions.Entity;

public sealed class ShellTaskEntityRegistry : MapRegistry<ObjectId, ShellTaskEntity> {
    private readonly SecondaryIndex<ObjectId, ShellTaskEntity, TaskExecutionStatus> _byStatus;

    /// <summary>构造 ShellTaskEntityRegistry，初始化次级索引</summary>
    public ShellTaskEntityRegistry() {
        _byStatus = CreateIndex(t => t.Status);
    }

    internal void Add(ObjectId id, ShellTaskEntity task) => AddCore(id, task);
    internal bool Remove(ObjectId id) => RemoveCore(id);

    /// <summary>状态转换 — 更新 ShellTaskEntity.Status 并同步次级索引</summary>
    public void TransitionStatus(ObjectId id, TaskExecutionStatus newState) {
        var entity = Get(id);
        if (entity is null) return;
        var oldState = entity.Status;
        if (oldState == newState) return;
        entity.Status = newState;
        Reindex(_byStatus, id, oldState, newState);
    }

    /// <summary>按执行状态获取 Shell 任务实体集合（O(1) 索引查找）。</summary>
    public IEnumerable<ShellTaskEntity> GetByStatus(TaskExecutionStatus status) => _byStatus.GetValues(status, AsDictionary());
}
