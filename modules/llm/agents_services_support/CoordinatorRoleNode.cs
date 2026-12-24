namespace Core.Agents;

/// <summary>协调者角色节点。</summary>
[NodeFactory(AgentRoleNodes.ConsumerId, Id)]
public sealed class CoordinatorRoleNode : IAgentRoleNode {
    /// <summary>节点 ID 常量 — 同时供特性与属性使用，避免两处字面量漂移。</summary>
    public const string Id = "coordinator";

    /// <inheritdoc />
    public NodeId NodeId => NodeId.From(Id);

    /// <inheritdoc />
    public AgentRoleProfile Profile => AgentRoleNodes.ProfileOf(NodeId.From(Id));
}
