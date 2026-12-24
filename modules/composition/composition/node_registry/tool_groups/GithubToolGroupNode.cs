namespace JoinCode.Composition.NodeRegistry;

/// <summary>GitHub 全量操作组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class GithubToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.Github;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
