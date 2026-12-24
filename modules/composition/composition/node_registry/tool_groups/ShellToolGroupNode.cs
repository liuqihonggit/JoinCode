namespace JoinCode.Composition.NodeRegistry;

/// <summary>shell 命令组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class ShellToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.Shell;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
