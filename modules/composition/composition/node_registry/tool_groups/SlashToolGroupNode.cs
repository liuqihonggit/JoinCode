namespace JoinCode.Composition.NodeRegistry;

/// <summary>斜杠命令组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class SlashToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.Slash;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
