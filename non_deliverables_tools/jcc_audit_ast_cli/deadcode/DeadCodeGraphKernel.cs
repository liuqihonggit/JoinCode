namespace JccAuditCli;

/// <summary>位图 BFS 结果。</summary>
/// <param name="Visited">可达位图。</param>
/// <param name="Parent">父指针数组（-2 未访问，-1 根）。</param>
internal sealed record DeadCodeBfsOutcome(DeadCodeBitset Visited, int[] Parent);

/// <summary>
/// 数据导向图内核：int 节点 + CSR 邻接 + 位图 frontier + 运行时 SIMD 分发 + 并行建图。
/// </summary>
internal static class DeadCodeGraphKernel {
    /// <summary>并行构建 CSR 邻接表（按源节点排序去重）。</summary>
    /// <param name="graph">全局图（节点与索引已就绪）。</param>
    /// <param name="projectFacts">项目事实。</param>
    /// <param name="jobs">并行度；小于等于 0 使用 CPU 核数。</param>
    public static void BuildAdjacency(
        DeadCodeGlobalGraph graph, IReadOnlyList<DeadCodeProjectFacts> projectFacts, int jobs) {
        var nodeCount = graph.Nodes.Count;
        var (sources, targetsRaw) = CollectRawEdges(graph, projectFacts);
        var counts = new int[nodeCount];
        ParallelRange(sources.Length, jobs, i => Interlocked.Increment(ref counts[sources[i]]));
        var offsets = PrefixSum(counts);
        var cursors = new int[nodeCount];
        Array.Copy(offsets, 0, cursors, 0, nodeCount);
        var targets = new int[sources.Length];
        ParallelRange(sources.Length, jobs, i => {
            var source = sources[i];
            var position = Interlocked.Increment(ref cursors[source]) - 1;
            targets[position] = targetsRaw[i];
        });
        var uniqueCounts = new int[nodeCount];
        ParallelRange(nodeCount, jobs, source => {
            uniqueCounts[source] = SortAndDedupe(targets, offsets[source], offsets[source + 1]);
        });
        var uniqueOffsets = PrefixSum(uniqueCounts);
        var uniqueTargets = new int[uniqueOffsets[nodeCount]];
        ParallelRange(nodeCount, jobs, source => {
            Array.Copy(targets, offsets[source], uniqueTargets, uniqueOffsets[source], uniqueCounts[source]);
        });
        graph.EdgeOffsets = uniqueOffsets;
        graph.EdgeTargets = uniqueTargets;
    }

    private static void ParallelRange(int count, int jobs, Action<int> body) {
        if (count <= 0) return;
        Enumerable.Range(0, count)
            .AsParallel()
            .WithDegreeOfParallelism(NormalizeJobs(jobs))
            .ForAll(body);
    }

    /// <summary>位图分层 BFS（同一层按节点索引升序展开，保证确定性）。</summary>
    /// <param name="graph">全局图。</param>
    /// <param name="roots">根的位图。</param>
    /// <param name="useSimd">是否允许位图合并使用 SIMD。</param>
    /// <returns>可达位图与父指针。</returns>
    public static DeadCodeBfsOutcome Bfs(DeadCodeGlobalGraph graph, DeadCodeBitset roots, bool useSimd) {
        var nodeCount = graph.Nodes.Count;
        var visited = new DeadCodeBitset(nodeCount);
        var parent = new int[nodeCount];
        Array.Fill(parent, -2);
        var frontier = new DeadCodeBitset(nodeCount);
        SeedRoots(roots, visited, frontier, parent);
        while (!frontier.IsEmpty()) {
            var next = new DeadCodeBitset(nodeCount);
            ExpandFrontier(graph, frontier, visited, next, parent);
            if (next.IsEmpty()) break;
            visited.OrWith(next, useSimd);
            frontier = next;
        }
        return new DeadCodeBfsOutcome(visited, parent);
    }

    private static (int[] Sources, int[] Targets) CollectRawEdges(
        DeadCodeGlobalGraph graph, IReadOnlyList<DeadCodeProjectFacts> projectFacts) {
        var sources = new List<int>();
        var targets = new List<int>();
        foreach (var project in projectFacts) {
            foreach (var edge in project.Edges) {
                if (!graph.IndexById.TryGetValue(edge.SourceId, out var source)) continue;
                if (!graph.IndexById.TryGetValue(edge.TargetId, out var target)) continue;
                sources.Add(source);
                targets.Add(target);
            }
        }
        return (sources.ToArray(), targets.ToArray());
    }

    private static int[] PrefixSum(int[] counts) {
        var offsets = new int[counts.Length + 1];
        for (var i = 0; i < counts.Length; i++) offsets[i + 1] = offsets[i] + counts[i];
        return offsets;
    }

    private static int NormalizeJobs(int jobs) => jobs > 0 ? jobs : Math.Max(1, Environment.ProcessorCount);

    private static int SortAndDedupe(int[] targets, int start, int end) {
        if (end <= start) return 0;
        if (end - start > 1) Array.Sort(targets, start, end - start);
        var write = start;
        var last = -1;
        var hasLast = false;
        for (var i = start; i < end; i++) {
            var value = targets[i];
            if (hasLast && value == last) continue;
            targets[write++] = value;
            last = value;
            hasLast = true;
        }
        return write - start;
    }

    private static void SeedRoots(DeadCodeBitset roots, DeadCodeBitset visited, DeadCodeBitset frontier, int[] parent) {
        var words = roots.Words;
        for (var wordIndex = 0; wordIndex < words.Length; wordIndex++) {
            var bits = words[wordIndex];
            while (bits != 0) {
                var bit = BitOperations.TrailingZeroCount(bits);
                bits &= bits - 1;
                var root = (wordIndex << 6) + bit;
                if (root >= visited.BitCount || !visited.SetIfNew(root)) continue;
                frontier.Set(root);
                parent[root] = -1;
            }
        }
    }

    private static void ExpandFrontier(
        DeadCodeGlobalGraph graph, DeadCodeBitset frontier, DeadCodeBitset visited, DeadCodeBitset next, int[] parent) {
        var nodeCount = graph.Nodes.Count;
        var words = frontier.Words;
        for (var wordIndex = 0; wordIndex < words.Length; wordIndex++) {
            var bits = words[wordIndex];
            while (bits != 0) {
                var bit = BitOperations.TrailingZeroCount(bits);
                bits &= bits - 1;
                var current = (wordIndex << 6) + bit;
                if (current >= nodeCount) continue;
                ExpandNode(graph, current, visited, next, parent);
            }
        }
    }

    private static void ExpandNode(
        DeadCodeGlobalGraph graph, int current, DeadCodeBitset visited, DeadCodeBitset next, int[] parent) {
        var start = graph.EdgeOffsets[current];
        var end = graph.EdgeOffsets[current + 1];
        for (var i = start; i < end; i++) TryDiscover(graph.EdgeTargets[i], current, visited, next, parent);
        if (!graph.DispatchBySlot.TryGetValue(current, out var targets)) return;
        foreach (var target in targets) {
            if (graph.InstantiatedTypes.Contains(target.DeclaringTypeId))
                TryDiscover(target.ImplNodeId, current, visited, next, parent);
        }
    }

    private static void TryDiscover(int target, int current, DeadCodeBitset visited, DeadCodeBitset next, int[] parent) {
        if (visited.Contains(target)) return;
        if (next.SetIfNew(target)) parent[target] = current;
    }
}