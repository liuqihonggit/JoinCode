namespace JoinCode.Composition.NodeRegistry;

/// <summary>
/// 节点注册条目 — 内部数据结构，存储节点的工厂函数
/// </summary>
internal sealed class NodeEntry {
    private readonly Func<IServiceProvider, NodeMetadata?, INode> _factory;
    private INode? _cachedNode;

    internal NodeEntry(NodeId nodeId, Func<IServiceProvider, NodeMetadata?, INode> factory) {
        NodeId = nodeId;
        _factory = factory;
    }

    /// <summary>节点唯一标识</summary>
    public NodeId NodeId { get; }

    /// <summary>
    /// 从 DI 容器创建节点实例（首次创建后缓存，线程安全）。
    /// metadata 由调用方从 Profile 的 <c>meta.*</c> 保留键解析后传入（G4 真实注入链）。
    /// </summary>
    public INode CreateNode(IServiceProvider sp, NodeMetadata? metadata = null) {
        if (_cachedNode is not null) return _cachedNode;
        var node = _factory(sp, metadata);
        Interlocked.CompareExchange(ref _cachedNode, node, null);
        return _cachedNode;
    }
}
