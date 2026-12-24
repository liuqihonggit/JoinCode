namespace JoinCode.Composition.NodeRegistry;

/// <summary>MCP 连接与配置组节点。</summary>
[NodeFactory(ToolGroupNodes.ConsumerId, Id)]
public sealed class McpToolGroupNode : ToolGroupNodeBase {
    /// <summary>节点 ID。</summary>
    public const string Id = ToolGroupDeclaration.Mcp;

    /// <inheritdoc />
    public override NodeId NodeId => NodeId.From(Id);
}
