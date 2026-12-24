namespace JoinCode.Composition.NodeRegistry;

/// <summary>文件与符号搜索组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class SearchToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.Search;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
