namespace Core.Agents;

/// <summary>验证执行者角色节点。</summary>
[NodeFactory(AgentRoleNodes.ConsumerId, Id)]
public sealed class ExecutorVerificationRoleNode : IAgentRoleNode {
    /// <summary>节点 ID 常量。</summary>
    public const string Id = "executor-verification";

    /// <inheritdoc />
    public string NodeId => Id;

    /// <inheritdoc />
    public AgentRoleProfile Profile => AgentRoleNodes.ProfileOf(Id);
}
