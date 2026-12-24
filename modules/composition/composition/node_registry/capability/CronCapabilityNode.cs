namespace JoinCode.Composition.NodeRegistry;

/// <summary>定时任务能力节点。</summary>
public sealed class CronCapabilityNode : ICapabilityNode {
    /// <summary>节点 ID。</summary>
    public const string Id = CapabilityNodes.Cron;

    /// <inheritdoc />
    public NodeId NodeId => NodeId.From(Id);

    /// <inheritdoc />
    public string Summary => "cron 定时任务存储与 CronGoalBridge（ICronTaskStore）";

    /// <inheritdoc />
    public NodeMetadata Metadata => NodeMetadata.Unspecified;

    /// <inheritdoc />
    public NodeState State => NodeState.Active;
}
