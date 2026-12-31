namespace JoinCode.Abstractions.Entity;

/// <summary>权限请求实体查询视图 — 从统一身份映射读取，不重复保存对象字典。</summary>
public sealed class PermissionRequestEntityRegistry : EntityRegistryView<PermissionRequestEntity> {
    /// <summary>状态转换 — 更新 PermissionRequestEntity.Status。</summary>
    public void TransitionStatus(ObjectId id, TaskExecutionStatus newState) {
        var entity = Get(id);
        if (entity is null) return;
        entity.Status = newState;
    }

    /// <summary>获取所有待处理的权限请求。</summary>
    public IEnumerable<PermissionRequestEntity> GetPending() => Where(r => r.Status == TaskExecutionStatus.Pending);
}
