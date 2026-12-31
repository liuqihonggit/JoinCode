namespace JoinCode.Abstractions.Entity;

/// <summary>
/// Goal 注册器 — 基于统一身份映射的查询视图，不重复保存对象字典。
/// </summary>
public sealed class GoalRegistry : EntityRegistryView<Goal> {
    /// <summary>状态转换 — 更新 Goal.Status。</summary>
    public void TransitionStatus(ObjectId id, GoalStatus newState) {
        var entity = Get(id);
        if (entity is null) return;
        entity.Status = newState;
    }

    /// <summary>按状态获取目标。</summary>
    public IEnumerable<Goal> GetByStatus(GoalStatus status)
        => Where(g => g.Status == status);

    /// <summary>获取正在追求的目标。</summary>
    public IEnumerable<Goal> GetPursuing()
        => Where(g => g.Status == GoalStatus.Pursuing);
}
