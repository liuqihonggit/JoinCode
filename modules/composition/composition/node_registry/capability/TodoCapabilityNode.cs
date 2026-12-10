namespace JoinCode.Composition.NodeRegistry;

/// <summary>待办能力节点。</summary>
[NodeFactory(CapabilityNodes.ConsumerId, Id)]
public sealed class TodoCapabilityNode : ICapabilityNode {
    /// <summary>节点 ID。</summary>
    public const string Id = CapabilityNodes.Todo;

    /// <inheritdoc />
    public string NodeId => Id;

    /// <inheritdoc />
    public string Summary => "待办事项增删改查与进度跟踪（ITodoService）";

    /// <inheritdoc />
    public NodeMetadata Metadata => NodeMetadata.Unspecified;

    /// <inheritdoc />
    public NodeState State => NodeState.Active;
}
