namespace JoinCode.Abstractions.Entity;

public sealed class PermissionRequestEntityRegistry : MapRegistry<ObjectId, PermissionRequestEntity> {
    private readonly SecondaryIndex<ObjectId, PermissionRequestEntity, TaskExecutionStatus> _byStatus;

    /// <summary>构造 PermissionRequestEntityRegistry，初始化次级索引</summary>
    public PermissionRequestEntityRegistry() {
        _byStatus = CreateIndex(r => r.Status);
    }

    internal void Add(ObjectId id, PermissionRequestEntity request) => AddCore(id, request);
    internal bool Remove(ObjectId id) => RemoveCore(id);

    /// <summary>状态转换 — 更新 PermissionRequestEntity.Status 并同步次级索引</summary>
    public void TransitionStatus(ObjectId id, TaskExecutionStatus newState) {
        var entity = Get(id);
        if (entity is null) return;
        var oldState = entity.Status;
        if (oldState == newState) return;
        entity.Status = newState;
        Reindex(_byStatus, id, oldState, newState);
    }

    /// <summary>获取所有待处理的权限请求（O(1) 索引查找）。</summary>
    public IEnumerable<PermissionRequestEntity> GetPending() => _byStatus.GetValues(TaskExecutionStatus.Pending, AsDictionary());
}
