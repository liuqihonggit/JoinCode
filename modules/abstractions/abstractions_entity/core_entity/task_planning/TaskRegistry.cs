namespace JoinCode.Abstractions.Entity;

/// <summary>
/// Task 注册器 — 基于统一身份映射的查询视图，不重复保存对象字典。
/// </summary>
public sealed class TaskRegistry : EntityRegistryView<AgentTask> {
    /// <summary>按状态获取任务。</summary>
    public IEnumerable<AgentTask> GetByStatus(TaskExecutionStatus status)
        => Where(t => t.Status == status);

    /// <summary>按执行者获取任务。</summary>
    public IEnumerable<AgentTask> GetByAssignee(ObjectId assigneeId)
        => Where(t => (t.AssigneeObjectId ?? ObjectId.Empty) == assigneeId);

    /// <summary>按类型获取任务。</summary>
    public IEnumerable<AgentTask> GetByType(TaskType type)
        => Where(t => t.Type == type);
}
