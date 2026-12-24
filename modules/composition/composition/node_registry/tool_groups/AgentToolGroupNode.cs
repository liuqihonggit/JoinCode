namespace JoinCode.Composition.NodeRegistry;

/// <summary>子代理与 worktree 管理组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class AgentToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.Agent;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
