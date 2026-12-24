namespace JoinCode.Composition.NodeRegistry;

/// <summary>桌面自动化与图像处理组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class MediaToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.Media;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
