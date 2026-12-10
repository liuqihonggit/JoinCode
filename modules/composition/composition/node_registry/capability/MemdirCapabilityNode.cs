namespace JoinCode.Composition.NodeRegistry;

/// <summary>记忆目录能力节点。</summary>
[NodeFactory(CapabilityNodes.ConsumerId, Id)]
public sealed class MemdirCapabilityNode : ICapabilityNode {
    /// <summary>节点 ID。</summary>
    public const string Id = CapabilityNodes.Memdir;

    /// <inheritdoc />
    public string NodeId => Id;

    /// <inheritdoc />
    public string Summary => "记忆目录与上下文压缩（IMemoryManagementService）";

    /// <inheritdoc />
    public NodeMetadata Metadata => NodeMetadata.Unspecified;

    /// <inheritdoc />
    public NodeState State => NodeState.Active;
}
