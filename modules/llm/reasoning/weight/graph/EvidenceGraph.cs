namespace JoinCode.Reasoning.Weight.Graph;

/// <summary>
/// 证据图节点 — 用于图神经网络风格的消息传递
/// </summary>
public sealed class EvidenceGraphNode {
    /// <summary>
    /// 证据标识
    /// </summary>
    public required EvidenceId EvidenceId { get; init; }

    /// <summary>
    /// 初始权重
    /// </summary>
    public double InitialWeight { get; set; }

    /// <summary>
    /// 当前权重（消息传递后动态更新）
    /// </summary>
    public double CurrentWeight { get; set; }
}

/// <summary>
/// 证据图边 — 节点间关系
/// </summary>
public sealed class EvidenceGraphEdge {
    /// <summary>
    /// 源节点标识
    /// </summary>
    public required EvidenceId SourceId { get; init; }

    /// <summary>
    /// 目标节点标识
    /// </summary>
    public required TargetId TargetId { get; init; }

    /// <summary>
    /// 关系强度，默认 1.0
    /// </summary>
    public double RelationshipStrength { get; init; } = 1.0;

    /// <summary>
    /// 边标签；可选
    /// </summary>
    public string? Label { get; init; }
}

/// <summary>
/// 证据图 — 图神经网络风格的消息传递和信任度传播
/// </summary>
public sealed class EvidenceGraph {
    private ImmutableHamT<string, EvidenceGraphNode> _nodes = ImmutableHamT<string, EvidenceGraphNode>.Empty;
    private ImmutableHamT<(EvidenceId SourceId, TargetId TargetId), EvidenceGraphEdge> _edges = ImmutableHamT<(EvidenceId SourceId, TargetId TargetId), EvidenceGraphEdge>.Empty;
    private readonly EvidenceWeightCalculator _calculator = new();

    /// <summary>
    /// 消息传递自保持权重
    /// </summary>
    public double SelfRetention { get; init; } = 0.6;

    /// <summary>
    /// 消息传递邻居聚合权重
    /// </summary>
    public double NeighborAggregation { get; init; } = 0.4;

    /// <summary>
    /// 默认消息传递迭代次数
    /// </summary>
    public int DefaultIterations { get; init; } = 3;

    /// <summary>
    /// 添加节点
    /// </summary>
    public void AddNode(EvidenceRecord evidence, int corroborationCount = 0) {
        var weight = _calculator.CalculateWeight(evidence, corroborationCount);
        var node = new EvidenceGraphNode {
            EvidenceId = EvidenceId.From(evidence.Id),
            InitialWeight = weight.Total,
            CurrentWeight = weight.Total,
        };
        while (true) {
            var current = _nodes;
            if (Interlocked.CompareExchange(ref _nodes, current.SetItem(evidence.Id, node), current) == current) return;
        }
    }

    /// <summary>
    /// 添加边
    /// </summary>
    public void AddEdge(EvidenceId sourceId, TargetId targetId, double strength = 1.0, string? label = null) {
        var edge = new EvidenceGraphEdge {
            SourceId = sourceId,
            TargetId = targetId,
            RelationshipStrength = strength,
            Label = label,
        };
        while (true) {
            var current = _edges;
            if (Interlocked.CompareExchange(ref _edges, current.SetItem((sourceId, targetId), edge), current) == current) return;
        }
    }

    /// <summary>
    /// 执行消息传递迭代
    /// </summary>
    public void ApplyMessagePassing(int? iterations = null) {
        var iters = iterations ?? DefaultIterations;

        for (var iter = 0; iter < iters; iter++) {
            var nodesSnapshot = _nodes;
            var newWeights = new Dictionary<string, double>();

            foreach (var node in nodesSnapshot.Values) {
                var neighborMessages = GetNeighbors(NodeId.From(node.EvidenceId.Value))
                    .Select(n => n.CurrentWeight * GetEdgeStrength(DagNodeId.From(node.EvidenceId.Value), DagNodeId.From(n.EvidenceId.Value)))
                    .ToList();

                newWeights[node.EvidenceId.Value] =
                    SelfRetention * node.CurrentWeight +
                    NeighborAggregation * (neighborMessages.Count > 0 ? neighborMessages.Average() : 0);
            }

            foreach (var kvp in newWeights) {
                if (nodesSnapshot.TryGetValue(kvp.Key, out var node)) {
                    node.CurrentWeight = kvp.Value;
                }
            }
        }
    }

    /// <summary>
    /// 获取节点信任评分 — 基础权重 + 图结构影响
    /// </summary>
    public double GetNodeTrustScore(NodeId nodeId) {
        if (!_nodes.TryGetValue(nodeId.Value, out var node)) return 0;

        var baseWeight = node.InitialWeight;
        var graphBoost = CalculateGraphCentrality(nodeId);
        var consensusBoost = CalculateNeighborConsensus(nodeId);

        return baseWeight * (0.6 + 0.4 * graphBoost) * (1.0 + consensusBoost * 0.2);
    }

    /// <summary>
    /// 获取所有节点
    /// </summary>
    public IReadOnlyDictionary<string, EvidenceGraphNode> GetAllNodes() => _nodes;

    /// <summary>
    /// 获取所有边的快照拷贝
    /// </summary>
    public EvidenceGraphEdge[] GetAllEdges() => _edges.Values.ToArray();

    private List<EvidenceGraphNode> GetNeighbors(NodeId nodeId) {
        var edgesSnapshot = _edges;
        var nodesSnapshot = _nodes;
        var neighborIds = edgesSnapshot.Values
            .Where(e => e.SourceId.Value == nodeId.Value || e.TargetId.Value == nodeId.Value)
            .Select(e => e.SourceId.Value == nodeId.Value ? e.TargetId.Value : e.SourceId.Value)
            .ToHashSet();

        return neighborIds
            .Where(id => nodesSnapshot.ContainsKey(id))
            .Select(id => nodesSnapshot[id])
            .ToList();
    }

    internal double GetEdgeStrength(DagNodeId fromId, DagNodeId toId) {
        var edges = _edges;
        if (edges.TryGetValue((EvidenceId.From(fromId.Value), TargetId.From(toId.Value)), out var edge))
            return edge.RelationshipStrength;
        if (edges.TryGetValue((EvidenceId.From(toId.Value), TargetId.From(fromId.Value)), out var reverseEdge))
            return reverseEdge.RelationshipStrength;
        return 1.0;
    }

    internal double CalculateGraphCentrality(NodeId nodeId) {
        var edges = _edges;
        var nodes = _nodes;
        var inDegree = edges.Values.Count(e => e.TargetId.Value == nodeId.Value);
        var outDegree = edges.Values.Count(e => e.SourceId.Value == nodeId.Value);
        return nodes.Count > 0 ? (inDegree + outDegree) / (double)nodes.Count : 0;
    }

    internal double CalculateNeighborConsensus(NodeId nodeId) {
        var neighbors = GetNeighbors(nodeId);
        if (neighbors.Count == 0) return 0;

        var avgWeight = neighbors.Average(n => n.CurrentWeight);
        return avgWeight;
    }
}