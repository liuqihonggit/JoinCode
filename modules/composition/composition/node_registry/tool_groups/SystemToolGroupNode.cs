namespace JoinCode.Composition.NodeRegistry;

/// <summary>系统与进程组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class SystemToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.System;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
