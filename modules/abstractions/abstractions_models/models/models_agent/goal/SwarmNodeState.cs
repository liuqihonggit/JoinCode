namespace JoinCode.Abstractions.Models.Goal;

/// <summary>
/// 蜂群 DAG 子目标状态 — 每个节点是一个可独立循环、独立评估的子目标。
/// 依赖关系通过 DependsOn 表达，节点按拓扑顺序就绪。
/// </summary>
public sealed class SwarmNodeState {
    /// <summary>节点 ID（计划内唯一）</summary>
    public string NodeId { get; init; } = string.Empty;
    /// <summary>节点标题</summary>
    public string Title { get; init; } = string.Empty;
    /// <summary>子目标描述</summary>
    public string Objective { get; init; } = string.Empty;
    /// <summary>子目标验证方式/验收标准</summary>
    public string Verification { get; init; } = string.Empty;
    /// <summary>子目标附加约束</summary>
    public List<string> Constraints { get; init; } = [];
    /// <summary>依赖的上游节点 ID 列表</summary>
    public List<string> DependsOn { get; init; } = [];
    /// <summary>节点执行状态</summary>
    public GoalNodeStatus Status { get; set; } = GoalNodeStatus.Pending;
    /// <summary>最近一次执行该节点的子代理 ID</summary>
    public AgentId? AgentId { get; set; }
    /// <summary>子代理思考记录快照 — 每轮用户指令与子代理输出按顺序持久化，重启后作为上下文继续</summary>
    public List<ApiMessageDocument> ConversationSnapshot { get; set; } = [];
    /// <summary>最近一次快照更新时间</summary>
    public DateTime? SnapshotUpdatedAt { get; set; }
    /// <summary>是否被主代理屏蔽 — 屏蔽后不参与调度与重启，快照保留</summary>
    public bool IsBlocked { get; set; }
    /// <summary>最近一次停止/屏蔽原因</summary>
    public string? StopReason { get; set; }
    /// <summary>最近一轮输出</summary>
    public string? Output { get; set; }
    /// <summary>失败原因</summary>
    public string? Error { get; set; }
    /// <summary>最近一次节点评估结果</summary>
    public GoalEvaluationResult? Evaluation { get; set; }
    /// <summary>节点已完成轮次数</summary>
    public int TurnsCompleted { get; set; }
    /// <summary>节点累计 Token</summary>
    public int TokensUsed { get; set; }
}