namespace JoinCode.Composition.NodeRegistry;

/// <summary>任务能力节点。</summary>
[NodeFactory(CapabilityNodes.ConsumerId, Id)]
public sealed class TaskCapabilityNode : ICapabilityNode {
    /// <summary>节点 ID。</summary>
    public const string Id = CapabilityNodes.Task;

    /// <inheritdoc />
    public string NodeId => Id;

    /// <inheritdoc />
    public string Summary => "任务创建、查询与状态流转（ITaskService）";

    /// <inheritdoc />
    public NodeMetadata Metadata => NodeMetadata.Unspecified;

    /// <inheritdoc />
    public NodeState State => NodeState.Active;
}
