namespace JoinCode.Composition.NodeRegistry;

/// <summary>git 操作组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class GitToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.Git;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
