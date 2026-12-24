namespace JoinCode.Composition.NodeRegistry;

/// <summary>web 抓取与检索组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class WebToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.Web;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
