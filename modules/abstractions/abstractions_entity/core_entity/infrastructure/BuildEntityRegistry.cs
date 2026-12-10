namespace JoinCode.Abstractions.Entity;

public sealed class BuildEntityRegistry : MapRegistry<ObjectId, BuildEntity> {
    private readonly SecondaryIndex<ObjectId, BuildEntity, TaskExecutionStatus> _byStatus;

    /// <summary>构造 BuildEntityRegistry，初始化次级索引</summary>
    public BuildEntityRegistry() {
        _byStatus = CreateIndex(b => b.Status);
    }

    internal void Add(ObjectId id, BuildEntity build) => AddCore(id, build);
    internal bool Remove(ObjectId id) => RemoveCore(id);

    /// <summary>状态转换 — 更新 BuildEntity.Status 并同步次级索引</summary>
    public void TransitionStatus(ObjectId id, TaskExecutionStatus newState) {
        var entity = Get(id);
        if (entity is null) return;
        var oldState = entity.Status;
        if (oldState == newState) return;
        entity.Status = newState;
        Reindex(_byStatus, id, oldState, newState);
    }

    /// <summary>按执行状态获取构建实体集合（O(1) 索引查找）。</summary>
    public IEnumerable<BuildEntity> GetByStatus(TaskExecutionStatus status) => _byStatus.GetValues(status, AsDictionary());
}
