namespace JoinCode.Composition.NodeRegistry;

/// <summary>代码索引能力节点。</summary>
[NodeFactory(CapabilityNodes.ConsumerId, Id)]
public sealed class CodeIndexCapabilityNode : ICapabilityNode {
    /// <summary>节点 ID。</summary>
    public const string Id = CapabilityNodes.CodeIndex;

    /// <inheritdoc />
    public string NodeId => Id;

    /// <inheritdoc />
    public string Summary => "代码索引（CSharpLanguagePlugin / CodeIndexService）";

    /// <inheritdoc />
    public NodeMetadata Metadata => NodeMetadata.Unspecified;

    /// <inheritdoc />
    public NodeState State => NodeState.Active;
}
