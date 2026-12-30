namespace Structura.Dag;

/// <summary>
/// 通用有向无环图 — 拓扑排序、环检测、增量重算
/// </summary>
public sealed class Dag<T> {
    private readonly Dictionary<string, DagNode<T>> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DagEdge> _edges = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DagEdge> _edgesByEndpoints = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _adjacency = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _reverseAdjacency = new(StringComparer.Ordinal);
    private int _version;

    /// <summary>所有节点的只读视图(键=节点 ID)</summary>
    public IReadOnlyDictionary<string, DagNode<T>> Nodes => _nodes;
    /// <summary>所有边的只读视图(键=边 ID)</summary>
    public IReadOnlyDictionary<string, DagEdge> Edges => _edges;
    /// <summary>图版本号,每次结构变更(增删节点/边)递增</summary>
    public int Version => _version;

    /// <summary>
    /// 按端点 (fromId, toId) O(1) 查找边，替代 Edges.Values 线性扫描按 FromId/ToId 过滤
    /// </summary>
    public bool TryGetEdge(DagNodeId fromId, DagNodeId toId, [MaybeNullWhen(false)] out DagEdge edge) => _edgesByEndpoints.TryGetValue(EdgeKey(fromId, toId), out edge);

    /// <summary>
    /// 深拷贝快照 — 节点/边集合独立（节点负载引用共享），供 copy-on-write 发布使用。
    /// <para>快照发布后不再被修改，读侧可安全并发遍历。</para>
    /// </summary>
    /// <returns>与原图结构一致的新实例</returns>
    internal Dag<T> CloneSnapshot() {
        var clone = new Dag<T>();
        foreach (var node in _nodes.Values) {
            clone._nodes[node.Id] = new DagNode<T> {
                Id = node.Id,
                Payload = node.Payload,
                Version = node.Version,
            };
            clone._adjacency[node.Id] = new HashSet<string>(StringComparer.Ordinal);
            clone._reverseAdjacency[node.Id] = new HashSet<string>(StringComparer.Ordinal);
        }

        foreach (var edge in _edges.Values) {
            clone.AddEdgeInternal(new DagEdge {
                Id = edge.Id,
                FromId = edge.FromId,
                ToId = edge.ToId,
                Label = edge.Label,
                Weight = edge.Weight,
            });
        }

        clone._version = _version;
        return clone;
    }

    private static string EdgeKey(DagNodeId fromId, DagNodeId toId) => string.Concat(fromId.Value, "\0", toId.Value);

    /// <summary>
    /// 添加节点
    /// </summary>
    public DagResult AddNode(DagNode<T> node) {
        ArgumentNullException.ThrowIfNull(node);
        if (string.IsNullOrEmpty(node.Id))
            throw new ArgumentException("节点 Id 不能为 null 或空", nameof(node));
        if (_nodes.ContainsKey(node.Id))
            return DagResult.Fail($"Node already exists: {node.Id}");

        _nodes[node.Id] = node;
        if (!_adjacency.ContainsKey(node.Id))
            _adjacency[node.Id] = new HashSet<string>(StringComparer.Ordinal);
        if (!_reverseAdjacency.ContainsKey(node.Id))
            _reverseAdjacency[node.Id] = new HashSet<string>(StringComparer.Ordinal);
        _version++;
        return DagResult.Ok();
    }

    /// <summary>
    /// 添加边 — 自动检测环
    /// </summary>
    public DagResult AddEdge(DagEdge edge) {
        ArgumentNullException.ThrowIfNull(edge);
        if (edge.FromId.IsEmpty)
            throw new ArgumentException("边 FromId 不能为 null 或空", nameof(edge));
        if (edge.ToId.IsEmpty)
            throw new ArgumentException("边 ToId 不能为 null 或空", nameof(edge));
        if (!_nodes.ContainsKey(edge.FromId.Value))
            return DagResult.Fail($"Source node not found: {edge.FromId.Value}");
        if (!_nodes.ContainsKey(edge.ToId.Value))
            return DagResult.Fail($"Target node not found: {edge.ToId.Value}");

        if (WouldCreateCycle(edge.FromId, edge.ToId))
            return DagResult.Cycle(FindCyclePath(edge.FromId, edge.ToId));

        AddEdgeInternal(edge);
        return DagResult.Ok();
    }

    /// <summary>
    /// 添加边 — 允许产生环（用于环检测场景，如 DI 审计）
    /// </summary>
    public DagResult TryAddEdge(DagEdge edge) {
        if (!_nodes.ContainsKey(edge.FromId.Value))
            return DagResult.Fail($"Source node not found: {edge.FromId.Value}");
        if (!_nodes.ContainsKey(edge.ToId.Value))
            return DagResult.Fail($"Target node not found: {edge.ToId.Value}");

        AddEdgeInternal(edge);
        return DagResult.Ok();
    }

    /// <summary>
    /// 判断添加 from→to 边是否会产生环
    /// </summary>
    public bool WouldCreateCycle(DagNodeId fromId, DagNodeId toId) {
        if (fromId == toId) return true;
        return GetDescendants(toId).Any(d => d.Id == fromId.Value);
    }

    /// <summary>
    /// 静态工具：判断在给定邻接表中添加 from→to 是否会产生环（无需构建 Dag 实例）
    /// </summary>
    public static bool WouldCreateCycle(IReadOnlyDictionary<string, IReadOnlyList<string>> adjacency, DagNodeId fromId, DagNodeId toId) {
        if (fromId == toId) return true;

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(toId.Value);

        while (queue.Count > 0) {
            var current = queue.Dequeue();
            if (current == fromId.Value) return true;
            if (!visited.Add(current)) continue;

            if (adjacency.TryGetValue(current, out var targets)) {
                foreach (var target in targets)
                    queue.Enqueue(target);
            }
        }

        return false;
    }

    /// <summary>
    /// 移除节点 — 同时移除关联边
    /// </summary>
    public DagResult RemoveNode(DagNodeId nodeId) {
        if (!_nodes.TryGetValue(nodeId.Value, out var node))
            return DagResult.Fail($"Node not found: {nodeId}");

        var edgeIdsToRemove = node.InEdgeIds.Concat(node.OutEdgeIds).ToList();
        foreach (var edgeId in edgeIdsToRemove) {
            RemoveEdgeInternal(DagEdgeId.From(edgeId));
        }

        _adjacency.Remove(nodeId.Value);
        foreach (var targets in _adjacency.Values)
            targets.Remove(nodeId.Value);

        _reverseAdjacency.Remove(nodeId.Value);
        foreach (var sources in _reverseAdjacency.Values)
            sources.Remove(nodeId.Value);

        _nodes.Remove(nodeId.Value);
        _version++;
        return DagResult.Ok();
    }

    /// <summary>
    /// 移除边 — 保留节点
    /// </summary>
    public DagResult RemoveEdge(DagEdgeId edgeId) {
        if (!_edges.ContainsKey(edgeId.Value))
            return DagResult.Fail($"Edge not found: {edgeId.Value}");

        RemoveEdgeInternal(edgeId);
        _version++;
        return DagResult.Ok();
    }

    /// <summary>
    /// 拓扑排序 — Kahn 算法
    /// </summary>
    public IReadOnlyList<DagNode<T>> TopologicalSort() {
        var levels = TopologicalSortByLevels();
        return levels.SelectMany(level => level).ToList();
    }

    /// <summary>
    /// 拓扑排序（分层）— 返回按层级分组的节点列表，同层可并行执行
    /// </summary>
    public IReadOnlyList<IReadOnlyList<DagNode<T>>> TopologicalSortByLevels() {
        var inDegree = _nodes.Keys.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
        foreach (var edge in _edges.Values) {
            inDegree[edge.ToId.Value]++;
        }

        var currentLevel = new List<string>();
        foreach (var kvp in inDegree) {
            if (kvp.Value == 0)
                currentLevel.Add(kvp.Key);
        }

        var result = new List<IReadOnlyList<DagNode<T>>>();
        while (currentLevel.Count > 0) {
            var levelNodes = currentLevel.Select(id => _nodes[id]).ToList();
            result.Add(levelNodes);

            var nextLevel = new List<string>();
            foreach (var id in currentLevel) {
                if (!_adjacency.TryGetValue(id, out var targets)) continue;
                foreach (var targetId in targets) {
                    inDegree[targetId]--;
                    if (inDegree[targetId] == 0)
                        nextLevel.Add(targetId);
                }
            }

            currentLevel = nextLevel;
        }

        return result;
    }

    /// <summary>
    /// 检测是否存在环
    /// </summary>
    public bool HasCycle() {
        var sorted = TopologicalSort();
        return sorted.Count < _nodes.Count;
    }

    /// <summary>
    /// 查找所有环路径
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> FindAllCycles() {
        var cycles = new List<IReadOnlyList<string>>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var stack = new HashSet<string>(StringComparer.Ordinal);
        var path = new List<string>();

        foreach (var nodeId in _nodes.Keys) {
            DfsFindCycles(nodeId, visited, stack, path, cycles);
        }

        return cycles;
    }

    /// <summary>
    /// 获取节点的所有上游节点（依赖）
    /// </summary>
    public IEnumerable<DagNode<T>> GetAncestors(DagNodeId nodeId) {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();

        if (_reverseAdjacency.TryGetValue(nodeId.Value, out var parents)) {
            foreach (var p in parents) {
                queue.Enqueue(p);
            }
        }

        while (queue.Count > 0) {
            var id = queue.Dequeue();
            if (!result.Add(id)) continue;

            if (_reverseAdjacency.TryGetValue(id, out var grandParents)) {
                foreach (var gp in grandParents)
                    queue.Enqueue(gp);
            }
        }

        return result.Select(id => _nodes[id]);
    }

    /// <summary>
    /// 获取节点的所有下游节点（受影响者）
    /// </summary>
    public IEnumerable<DagNode<T>> GetDescendants(DagNodeId nodeId) {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();

        if (_adjacency.TryGetValue(nodeId.Value, out var children)) {
            foreach (var c in children)
                queue.Enqueue(c);
        }

        while (queue.Count > 0) {
            var id = queue.Dequeue();
            if (!result.Add(id)) continue;

            if (_adjacency.TryGetValue(id, out var grandChildren)) {
                foreach (var gc in grandChildren)
                    queue.Enqueue(gc);
            }
        }

        return result.Select(id => _nodes[id]);
    }

    /// <summary>
    /// 增量重算 — 从指定节点开始，沿拓扑序重算受影响的子图
    /// </summary>
    public IEnumerable<DagNode<T>> GetAffectedSubgraph(DagNodeId changedNodeId) {
        var descendants = GetDescendants(changedNodeId);
        var descendantIds = descendants.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        descendantIds.Add(changedNodeId.Value);

        var subgraphNodes = descendantIds
            .Select(id => _nodes[id])
            .ToList();

        var inDegree = subgraphNodes.ToDictionary(n => n.Id, _ => 0, StringComparer.Ordinal);
        foreach (var node in subgraphNodes) {
            foreach (var edgeId in node.InEdgeIds) {
                if (_edges.TryGetValue(edgeId, out var edge) && descendantIds.Contains(edge.FromId.Value))
                    inDegree[node.Id]++;
            }
        }

        var orderedIds = DagAlgorithms.KahnTraverseSubgraph(
            inDegree, descendantIds,
            id => _adjacency.TryGetValue(id, out var targets) ? targets : null);

        return orderedIds.Select(id => _nodes[id]);
    }

    /// <summary>
    /// 查找 from→to 产生的环路径
    /// </summary>
    private IReadOnlyList<string> FindCyclePath(DagNodeId fromId, DagNodeId toId) {
        var path = new List<string> { fromId.Value };
        var visited = new HashSet<string>(StringComparer.Ordinal) { fromId.Value };

        if (DfsFindPath(toId.Value, fromId.Value, visited, path))
            return path;

        return [fromId.Value, toId.Value];
    }

    private bool DfsFindPath(string current, string target, HashSet<string> visited, List<string> path) {
        if (current == target) return true;
        if (!_adjacency.TryGetValue(current, out var start)) return false;

        var frames = new Stack<(string Node, IEnumerator<string> Next, bool AddedPath)>();
        frames.Push((current, start.GetEnumerator(), false));

        while (frames.Count > 0) {
            var frame = frames.Peek();
            var descended = false;
            while (frame.Next.MoveNext()) {
                var next = frame.Next.Current;
                if (!visited.Add(next)) continue;

                path.Add(next);
                if (next == target) return true;

                if (_adjacency.TryGetValue(next, out var neighbors)) {
                    frames.Push((next, neighbors.GetEnumerator(), true));
                    descended = true;
                    break;
                }
                path.RemoveAt(path.Count - 1);
            }
            if (descended) continue;

            frames.Pop();
            frame.Next.Dispose();
            if (frame.AddedPath) path.RemoveAt(path.Count - 1);
        }

        return false;
    }

    private void DfsFindCycles(string nodeId, HashSet<string> visited, HashSet<string> stack, List<string> path, List<IReadOnlyList<string>> cycles) {
        if (stack.Contains(nodeId)) {
            RecordCycle(nodeId, path, cycles);
            return;
        }
        if (visited.Contains(nodeId)) return;

        var frames = new Stack<(string Node, IEnumerator<string>? Next)>();
        PushFrame(nodeId);

        while (frames.Count > 0) {
            var frame = frames.Peek();
            if (frame.Next is not null && frame.Next.MoveNext()) {
                var next = frame.Next.Current;
                if (stack.Contains(next)) RecordCycle(next, path, cycles);
                else if (!visited.Contains(next)) PushFrame(next);
                continue;
            }

            frames.Pop();
            frame.Next?.Dispose();
            stack.Remove(frame.Node);
            path.RemoveAt(path.Count - 1);
        }

        void PushFrame(string id) {
            visited.Add(id);
            stack.Add(id);
            path.Add(id);
            frames.Push((id, _adjacency.TryGetValue(id, out var neighbors) ? neighbors.GetEnumerator() : null));
        }
    }

    private static void RecordCycle(string nodeId, List<string> path, List<IReadOnlyList<string>> cycles) {
        var cycleStart = path.IndexOf(nodeId);
        if (cycleStart >= 0) cycles.Add(path.Skip(cycleStart).ToList());
    }

    private void RemoveEdgeInternal(DagEdgeId edgeId) {
        if (!_edges.TryGetValue(edgeId.Value, out var edge)) return;

        _nodes[edge.FromId.Value].OutEdgeIds.Remove(edgeId.Value);
        _nodes[edge.ToId.Value].InEdgeIds.Remove(edgeId.Value);
        _adjacency[edge.FromId.Value].Remove(edge.ToId.Value);
        _reverseAdjacency[edge.ToId.Value].Remove(edge.FromId.Value);
        _edgesByEndpoints.Remove(EdgeKey(edge.FromId, edge.ToId));
        _edges.Remove(edgeId.Value);
    }

    private void AddEdgeInternal(DagEdge edge) {
        _edges[edge.Id] = edge;
        _edgesByEndpoints[EdgeKey(edge.FromId, edge.ToId)] = edge;
        _nodes[edge.FromId.Value].OutEdgeIds.Add(edge.Id);
        _nodes[edge.ToId.Value].InEdgeIds.Add(edge.Id);
        _adjacency[edge.FromId.Value].Add(edge.ToId.Value);
        _reverseAdjacency[edge.ToId.Value].Add(edge.FromId.Value);
        _version++;
    }
}

/// <summary>
/// DAG 公共图算法工具 — 提供 Kahn 拓扑排序等纯函数,供 <see cref="Dag{T}"/> 和 <see cref="ImmutableDag{T}"/> 共享。
/// </summary>
internal static class DagAlgorithms {
    /// <summary>
    /// Kahn 拓扑排序子图:给定入度表、后代集合和邻接访问函数,返回拓扑序的节点 ID 列表。
    /// 纯函数:给定输入确定性地输出拓扑序(同层节点按入度归零顺序入队)。
    /// </summary>
    /// <param name="inDegree">子图各节点入度(可变,排序过程中递减)。</param>
    /// <param name="descendants">后代节点 ID 集合(仅遍历此集合内的节点)。</param>
    /// <param name="getAdjacent">按节点 ID 返回其正向邻接节点集合;无邻接返回 null。</param>
    /// <returns>拓扑序节点 ID 列表。</returns>
    internal static List<string> KahnTraverseSubgraph(
        Dictionary<string, int> inDegree,
        HashSet<string> descendants,
        Func<string, IEnumerable<string>?> getAdjacent) {
        var queue = new Queue<string>();
        foreach (var kvp in inDegree)
            if (kvp.Value == 0) queue.Enqueue(kvp.Key);
        var result = new List<string>();
        while (queue.Count > 0) {
            var id = queue.Dequeue();
            result.Add(id);
            var targets = getAdjacent(id);
            if (targets is null) continue;
            foreach (var targetId in targets) {
                if (!descendants.Contains(targetId)) continue;
                inDegree[targetId]--;
                if (inDegree[targetId] == 0) queue.Enqueue(targetId);
            }
        }
        return result;
    }
}