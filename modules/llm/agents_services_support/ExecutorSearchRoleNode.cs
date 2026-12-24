namespace Core.Agents;

/// <summary>搜索执行者角色节点。</summary>
[NodeFactory(AgentRoleNodes.ConsumerId, Id)]
public sealed class ExecutorSearchRoleNode : IAgentRoleNode {
    /// <summary>节点 ID 常量。</summary>
    public const string Id = "executor-search";

    /// <inheritdoc />
    public NodeId NodeId => NodeId.From(Id);

    /// <inheritdoc />
    public AgentRoleProfile Profile => AgentRoleNodes.ProfileOf(NodeId.From(Id));
}
