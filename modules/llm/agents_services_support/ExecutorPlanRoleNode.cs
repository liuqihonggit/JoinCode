namespace Core.Agents;

/// <summary>计划执行者角色节点。</summary>
[NodeFactory(AgentRoleNodes.ConsumerId, Id)]
public sealed class ExecutorPlanRoleNode : IAgentRoleNode {
    /// <summary>节点 ID 常量。</summary>
    public const string Id = "executor-plan";

    /// <inheritdoc />
    public string NodeId => Id;

    /// <inheritdoc />
    public AgentRoleProfile Profile => AgentRoleNodes.ProfileOf(Id);
}
