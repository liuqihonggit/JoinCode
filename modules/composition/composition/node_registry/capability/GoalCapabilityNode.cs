namespace JoinCode.Composition.NodeRegistry;

/// <summary>目标引擎能力节点。</summary>
public sealed class GoalCapabilityNode : ICapabilityNode {
    /// <summary>节点 ID。</summary>
    public const string Id = CapabilityNodes.Goal;

    /// <inheritdoc />
    public NodeId NodeId => NodeId.From(Id);

    /// <inheritdoc />
    public string Summary => "目标分解与执行调度（IGoalEngine / IGoalRegistry）";

    /// <inheritdoc />
    public NodeMetadata Metadata => NodeMetadata.Unspecified;

    /// <inheritdoc />
    public NodeState State => NodeState.Active;
}
