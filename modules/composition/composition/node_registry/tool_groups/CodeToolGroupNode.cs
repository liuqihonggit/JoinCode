namespace JoinCode.Composition.NodeRegistry;

/// <summary>notebook 与代码工作流组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class CodeToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.Code;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
