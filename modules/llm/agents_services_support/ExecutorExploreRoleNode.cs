namespace Core.Agents;

/// <summary>探索执行者角色节点。</summary>
[NodeFactory(AgentRoleNodes.ConsumerId, Id)]
public sealed class ExecutorExploreRoleNode : IAgentRoleNode {
    /// <summary>节点 ID 常量。</summary>
    public const string Id = "executor-explore";

    /// <inheritdoc />
    public string NodeId => Id;

    /// <inheritdoc />
    public AgentRoleProfile Profile => AgentRoleNodes.ProfileOf(Id);
}
