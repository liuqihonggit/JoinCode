namespace JoinCode.Abstractions.Models.Goal;

/// <summary>
/// 图/蜂群节点执行状态
/// </summary>
public enum GoalNodeStatus {
    /// <summary>待执行</summary>
    [EnumValue("pending")] Pending,
    /// <summary>执行中</summary>
    [EnumValue("running")] Running,
    /// <summary>已完成一轮思考，正在向主代理汇报/等待下一步指令</summary>
    [EnumValue("communicating")] Communicating,
    /// <summary>已停止（保留思考快照，可重启继续）</summary>
    [EnumValue("stopped")] Stopped,
    /// <summary>已完成</summary>
    [EnumValue("completed")] Completed,
    /// <summary>失败</summary>
    [EnumValue("failed")] Failed,
    /// <summary>跳过（条件路由未命中）</summary>
    [EnumValue("skipped")] Skipped
}