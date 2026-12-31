namespace JoinCode.Abstractions.Entity;

/// <summary>Shell 任务实体查询视图 — 从统一身份映射读取，不重复保存对象字典。</summary>
public sealed class ShellTaskEntityRegistry : EntityRegistryView<ShellTaskEntity> {
    /// <summary>状态转换 — 更新 ShellTaskEntity.Status。</summary>
    public void TransitionStatus(ObjectId id, TaskExecutionStatus newState) {
        var entity = Get(id);
        if (entity is null) return;
        entity.Status = newState;
    }

    /// <summary>按执行状态获取 Shell 任务实体集合。</summary>
    public IEnumerable<ShellTaskEntity> GetByStatus(TaskExecutionStatus status) => Where(t => t.Status == status);
}
