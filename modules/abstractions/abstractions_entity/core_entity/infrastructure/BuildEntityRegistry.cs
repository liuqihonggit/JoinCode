namespace JoinCode.Abstractions.Entity;

/// <summary>构建实体查询视图 — 从统一身份映射读取，不重复保存对象字典。</summary>
public sealed class BuildEntityRegistry : EntityRegistryView<BuildEntity> {
    /// <summary>状态转换 — 更新 BuildEntity.Status。</summary>
    public void TransitionStatus(ObjectId id, TaskExecutionStatus newState) {
        var entity = Get(id);
        if (entity is null) return;
        entity.Status = newState;
    }

    /// <summary>按执行状态获取构建实体集合。</summary>
    public IEnumerable<BuildEntity> GetByStatus(TaskExecutionStatus status) => Where(b => b.Status == status);
}
