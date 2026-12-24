namespace JoinCode.Composition.NodeRegistry;

/// <summary>工具自省与基础工具组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class ToolsToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.Tools;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
