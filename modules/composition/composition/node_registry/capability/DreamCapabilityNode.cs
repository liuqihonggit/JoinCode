namespace JoinCode.Composition.NodeRegistry;

/// <summary>Dream 后台整理能力节点。</summary>
[NodeFactory(CapabilityNodes.ConsumerId, Id)]
public sealed class DreamCapabilityNode : ICapabilityNode {
    /// <summary>节点 ID。</summary>
    public const string Id = CapabilityNodes.Dream;

    /// <inheritdoc />
    public string NodeId => Id;

    /// <inheritdoc />
    public string Summary => "Dream 后台整理任务（DreamPlugin / IDreamTaskRegistry）";

    /// <inheritdoc />
    public NodeMetadata Metadata => NodeMetadata.Unspecified;

    /// <inheritdoc />
    public NodeState State => NodeState.Active;
}
