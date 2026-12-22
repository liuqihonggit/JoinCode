namespace JoinCode.Abstractions.Models.Goal;

/// <summary>
/// 图/蜂群节点执行状态
/// </summary>
public enum GoalNodeStatus {
    /// <summary>待执行</summary>
    [EnumValue("pending")] Pending,
    /// <summary>执行中</summary>
    [EnumValue("running")] Running,
    /// <summary>已完成</summary>
    [EnumValue("completed")] Completed,
    /// <summary>失败</summary>
    [EnumValue("failed")] Failed,
    /// <summary>跳过（条件路由未命中）</summary>
    [EnumValue("skipped")] Skipped
}