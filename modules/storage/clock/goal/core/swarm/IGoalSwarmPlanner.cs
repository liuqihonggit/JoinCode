namespace Core.Goal;

/// <summary>
/// 蜂群 DAG 规划器接口 — 将总目标拆解为带依赖关系的子目标计划。
/// </summary>
public interface IGoalSwarmPlanner {
    /// <summary>
    /// 异步生成并校验蜂群计划 DAG。
    /// </summary>
    /// <param name="objective">总目标描述</param>
    /// <param name="verification">总体验证方式，可为空</param>
    /// <param name="constraints">总体约束列表</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已通过 DAG 校验的子目标计划</returns>
    Task<GoalSwarmPlan> PlanAsync(
        string objective,
        string? verification,
        IReadOnlyList<string> constraints,
        CancellationToken cancellationToken = default);
}

/// <summary>蜂群计划 — 已校验的子目标节点列表。</summary>
public sealed class GoalSwarmPlan {
    /// <summary>计划中的子目标节点</summary>
    public required IReadOnlyList<GoalSwarmPlannedNode> Nodes { get; init; }
}

/// <summary>蜂群计划中的单个子目标节点定义。</summary>
public sealed class GoalSwarmPlannedNode {
    /// <summary>节点 ID（计划内唯一）</summary>
    public required string NodeId { get; init; }
    /// <summary>节点标题</summary>
    public required string Title { get; init; }
    /// <summary>子目标描述</summary>
    public required string Objective { get; init; }
    /// <summary>子目标验证方式</summary>
    public required string Verification { get; init; }
    /// <summary>子目标约束</summary>
    public required List<string> Constraints { get; init; }
    /// <summary>依赖的上游节点 ID</summary>
    public required List<string> DependsOn { get; init; }
}