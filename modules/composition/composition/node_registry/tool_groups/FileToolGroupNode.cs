namespace JoinCode.Composition.NodeRegistry;

/// <summary>文件读写与编辑组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class FileToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.File;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
