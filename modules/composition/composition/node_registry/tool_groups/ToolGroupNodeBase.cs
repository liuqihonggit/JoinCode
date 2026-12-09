namespace JoinCode.Composition.NodeRegistry;

/// <summary>工具组节点基类 — 只有一个差异（<see cref="NodeId"/>），其余元数据完全一致。</summary>
public abstract class ToolGroupNodeBase : IToolGroupNode {
    /// <inheritdoc />
    public abstract string NodeId { get; }

    /// <inheritdoc />
    public NodeMetadata Metadata => NodeMetadata.Unspecified;

    /// <inheritdoc />
    public NodeState State => NodeState.Active;

    /// <inheritdoc />
    public string Summary => $"工具组 {NodeId}（exe 与工具清单见 resources/tools/cli_groups.yaml）";
}
