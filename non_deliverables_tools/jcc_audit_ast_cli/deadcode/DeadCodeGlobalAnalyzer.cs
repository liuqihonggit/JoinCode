namespace JccAuditCli;

/// <summary>
/// 全局跨项目图构建、两域可达性（主根/测试根）与三态判定。
/// </summary>
internal static class DeadCodeGlobalAnalyzer {
    /// <summary>构建全局图。</summary>
    /// <param name="projectFacts">各项目事实。</param>
    /// <returns>全局图。</returns>
    public static DeadCodeGlobalGraph BuildGraph(IReadOnlyList<DeadCodeProjectFacts> projectFacts) {
        var graph = new DeadCodeGlobalGraph();
        var methodMap = new Dictionary<string, DeadCodeMethodFact>(StringComparer.Ordinal);
        var allIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var project in projectFacts) CollectProjectIds(project, methodMap, allIds, graph.InstantiatedTypes);
        var orderedIds = allIds.OrderBy(id => id, StringComparer.Ordinal).ToList();
        for (var i = 0; i < orderedIds.Count; i++) {
            graph.IndexById[orderedIds[i]] = i;
            graph.Nodes.Add(methodMap.TryGetValue(orderedIds[i], out var fact) ? ToNode(fact) : CreateExternalNode(orderedIds[i]));
        }
        BuildAdjacency(graph, projectFacts);
        BuildDispatch(graph, projectFacts);
        BuildRoots(graph, projectFacts);
        return graph;
    }

    private static void CollectProjectIds(
        DeadCodeProjectFacts project,
        Dictionary<string, DeadCodeMethodFact> methodMap,
        HashSet<string> allIds,
        HashSet<string> instantiatedTypes) {
        foreach (var method in project.Methods) {
            if (methodMap.TryAdd(method.Id, method)) allIds.Add(method.Id);
        }
        foreach (var edge in project.Edges) {
            allIds.Add(edge.SourceId);
            allIds.Add(edge.TargetId);
        }
        foreach (var dispatch in project.Dispatches) {
            allIds.Add(dispatch.SlotId);
            allIds.Add(dispatch.ImplId);
        }
        foreach (var root in project.Roots) allIds.Add(root.MethodId);
        foreach (var type in project.InstantiatedTypes) instantiatedTypes.Add(type);
    }

    private static DeadCodeNode ToNode(DeadCodeMethodFact fact) => new() {
        Id = fact.Id,
        DisplayName = fact.DisplayName,
        Kind = fact.Kind,
        Project = fact.Project,
        FilePath = fact.FilePath,
        Line = fact.Line,
        ContainingTypeId = fact.ContainingTypeId,
        ContainingTypeDisplay = fact.ContainingTypeDisplay,
        IsCandidate = fact.IsCandidate,
        IsDispatchTarget = fact.IsDispatchTarget,
    };

    private static DeadCodeNode CreateExternalNode(string id) => new() {
        Id = id,
        DisplayName = id,
        Kind = "external",
        IsExternal = true,
    };

    private static void BuildAdjacency(DeadCodeGlobalGraph graph, IReadOnlyList<DeadCodeProjectFacts> projectFacts) {
        var edgeSets = new HashSet<int>[graph.Nodes.Count];
        for (var i = 0; i < edgeSets.Length; i++) edgeSets[i] = [];
        foreach (var project in projectFacts) {
            foreach (var edge in project.Edges) {
                if (!graph.IndexById.TryGetValue(edge.SourceId, out var source)) continue;
                if (!graph.IndexById.TryGetValue(edge.TargetId, out var target)) continue;
                edgeSets[source].Add(target);
            }
        }
        graph.Adjacency = new List<int>[graph.Nodes.Count];
        for (var i = 0; i < edgeSets.Length; i++) graph.Adjacency[i] = edgeSets[i].OrderBy(x => x).ToList();
    }

    private static void BuildDispatch(DeadCodeGlobalGraph graph, IReadOnlyList<DeadCodeProjectFacts> projectFacts) {
        var dispatchSets = new Dictionary<int, HashSet<DeadCodeDispatchTarget>>();
        foreach (var project in projectFacts) {
            foreach (var dispatch in project.Dispatches) {
                if (!graph.IndexById.TryGetValue(dispatch.SlotId, out var slotIndex)) continue;
                if (!graph.IndexById.TryGetValue(dispatch.ImplId, out var implIndex)) continue;
                AddDispatchTarget(dispatchSets, slotIndex, new DeadCodeDispatchTarget(implIndex, dispatch.DeclaringTypeId));
            }
        }
        foreach (var pair in dispatchSets) {
            graph.DispatchBySlot[pair.Key] = pair.Value
                .OrderBy(t => t.ImplNodeId)
                .ThenBy(t => t.DeclaringTypeId, StringComparer.Ordinal)
                .ToList();
        }
    }

    private static void AddDispatchTarget(
        Dictionary<int, HashSet<DeadCodeDispatchTarget>> dispatchSets, int slotIndex, DeadCodeDispatchTarget target) {
        if (!dispatchSets.TryGetValue(slotIndex, out var set)) {
            set = [];
            dispatchSets[slotIndex] = set;
        }
        set.Add(target);
    }

    private static void BuildRoots(DeadCodeGlobalGraph graph, IReadOnlyList<DeadCodeProjectFacts> projectFacts) {
        foreach (var project in projectFacts) {
            foreach (var root in project.Roots) {
                if (!graph.IndexById.TryGetValue(root.MethodId, out var index)) continue;
                var isTest = root.Kind.StartsWith("test", StringComparison.Ordinal);
                var target = isTest ? graph.TestRoots : graph.MainRoots;
                var info = new DeadCodeRootInfo(root.Kind, root.Detail);
                if (!target.TryGetValue(index, out var existing) || RootPriority(root.Kind) < RootPriority(existing.Kind)) {
                    target[index] = info;
                }
            }
        }
    }

    private static int RootPriority(string kind) => kind switch {
        "entry" or "test" => 0,
        "assembly" or "test-assembly" => 1,
        "contract" => 2,
        "static-ctor" => 3,
        "attribute" or "test-attribute" => 4,
        "attribute-arg" or "test-attribute-arg" => 5,
        "initializer" or "test-initializer" => 6,
        _ => 9,
    };

    /// <summary>计算主根与测试根两域可达性。</summary>
    /// <param name="graph">全局图。</param>
    /// <returns>可达性结果。</returns>
    public static DeadCodeReachabilityResult ComputeReachability(DeadCodeGlobalGraph graph) {
        var main = Bfs(graph, graph.MainRoots.Keys);
        var test = Bfs(graph, graph.TestRoots.Keys);
        return new DeadCodeReachabilityResult {
            MainReachable = main.Visited,
            MainParent = main.Parent,
            TestReachable = test.Visited,
            TestParent = test.Parent,
        };
    }

    private sealed record BfsOutcome(HashSet<int> Visited, Dictionary<int, int> Parent);

    private static BfsOutcome Bfs(DeadCodeGlobalGraph graph, IEnumerable<int> rootIds) {
        var visited = new HashSet<int>();
        var parent = new Dictionary<int, int>();
        var queue = new Queue<int>();
        foreach (var root in rootIds) {
            if (!visited.Add(root)) continue;
            parent[root] = -1;
            queue.Enqueue(root);
        }
        while (queue.Count > 0) {
            var current = queue.Dequeue();
            ExpandAdjacent(graph, current, visited, parent, queue);
            ExpandDispatch(graph, current, visited, parent, queue);
        }
        return new BfsOutcome(visited, parent);
    }

    private static void ExpandAdjacent(
        DeadCodeGlobalGraph graph, int current, HashSet<int> visited, Dictionary<int, int> parent, Queue<int> queue) {
        foreach (var next in graph.Adjacency[current]) MarkVisited(next, current, visited, parent, queue);
    }

    private static void ExpandDispatch(
        DeadCodeGlobalGraph graph, int current, HashSet<int> visited, Dictionary<int, int> parent, Queue<int> queue) {
        if (!graph.DispatchBySlot.TryGetValue(current, out var targets)) return;
        foreach (var target in targets) {
            if (!graph.InstantiatedTypes.Contains(target.DeclaringTypeId)) continue;
            MarkVisited(target.ImplNodeId, current, visited, parent, queue);
        }
    }

    private static void MarkVisited(int next, int current, HashSet<int> visited, Dictionary<int, int> parent, Queue<int> queue) {
        if (!visited.Add(next)) return;
        parent[next] = current;
        queue.Enqueue(next);
    }

    /// <summary>按三态生成报告。</summary>
    /// <param name="graph">全局图。</param>
    /// <param name="reach">可达性结果。</param>
    /// <param name="targetPath">目标路径。</param>
    /// <param name="totalProjects">项目数。</param>
    /// <param name="timings">分阶段耗时。</param>
    /// <returns>报告。</returns>
    public static DeadCodeReport BuildReport(
        DeadCodeGlobalGraph graph,
        DeadCodeReachabilityResult reach,
        string targetPath,
        int totalProjects,
        DeadCodeTimings timings) {
        var findings = BuildFindings(graph, reach, out var protectedCount);
        var dead = findings.Count(f => f.Verdict == DeadCodeVerdicts.Dead);
        var testOnly = findings.Count(f => f.Verdict == DeadCodeVerdicts.TestOnly);
        var uncertain = findings.Count(f => f.Verdict == DeadCodeVerdicts.Uncertain);
        return new DeadCodeReport {
            Mode = "audit",
            TargetPath = targetPath,
            TotalProjects = totalProjects,
            Summary = new DeadCodeSummary {
                Total = findings.Count,
                Dead = dead,
                TestOnly = testOnly,
                Uncertain = uncertain,
                Protected = protectedCount,
            },
            TimingsMs = timings,
            Findings = findings,
        };
    }

    private static List<DeadCodeFinding> BuildFindings(
        DeadCodeGlobalGraph graph, DeadCodeReachabilityResult reach, out int protectedCount) {
        var findings = new List<DeadCodeFinding>();
        protectedCount = 0;
        var uncertainReach = ComputeUncertainReachable(graph, reach);
        for (var index = 0; index < graph.Nodes.Count; index++) {
            var node = graph.Nodes[index];
            if (node.IsExternal) continue;
            if (reach.MainReachable.Contains(index)) {
                protectedCount++;
                continue;
            }
            if (!node.IsCandidate) continue;
            findings.Add(ClassifyFinding(graph, reach, uncertainReach, index, node));
        }
        findings.Sort((a, b) => string.CompareOrdinal(a.Symbol, b.Symbol));
        return findings;
    }

    private static HashSet<int> ComputeUncertainReachable(
        DeadCodeGlobalGraph graph, DeadCodeReachabilityResult reach) {
        var visited = new HashSet<int>();
        var queue = new Queue<int>();
        for (var i = 0; i < graph.Nodes.Count; i++) {
            var node = graph.Nodes[i];
            if (node.IsExternal || !node.IsDispatchTarget) continue;
            if (reach.MainReachable.Contains(i) || reach.TestReachable.Contains(i)) continue;
            if (visited.Add(i)) queue.Enqueue(i);
        }
        var ignoredParent = new Dictionary<int, int>();
        while (queue.Count > 0) {
            var current = queue.Dequeue();
            ExpandAdjacent(graph, current, visited, ignoredParent, queue);
            ExpandDispatch(graph, current, visited, ignoredParent, queue);
        }
        return visited;
    }

    private static DeadCodeFinding ClassifyFinding(
        DeadCodeGlobalGraph graph, DeadCodeReachabilityResult reach, HashSet<int> uncertainReach, int index, DeadCodeNode node) {
        if (reach.TestReachable.Contains(index)) {
            var root = FindRoot(reach.TestParent, graph.TestRoots, index);
            var path = BuildPath(graph, reach.TestParent, index);
            var reason = root?.Info is null ? "仅测试根可达" : $"仅测试根可达（保护根 {root.Info.Kind}:{root.Info.Detail}）";
            var rootId = root is null ? null : graph.Nodes[root.NodeId].Id;
            return CreateFinding(node, DeadCodeVerdicts.TestOnly, reason, rootId, path);
        }
        return ClassifyUnreachable(graph, uncertainReach.Contains(index), node);
    }

    private static DeadCodeFinding ClassifyUnreachable(DeadCodeGlobalGraph graph, bool uncertainReachable, DeadCodeNode node) {
        if (node.IsDispatchTarget) {
            var reason = graph.InstantiatedTypes.Contains(node.ContainingTypeId)
                ? "接口/虚分派未从可达槽位命中（RTA），实现可能被外部或动态调用"
                : "接口/虚分派无实例化点（RTA 未命中），可能漏注册或动态装配";
            return CreateFinding(node, DeadCodeVerdicts.Uncertain, reason, null, null);
        }
        if (uncertainReachable) {
            return CreateFinding(node, DeadCodeVerdicts.Uncertain,
                "仅经不确定分派/动态边界可达（上游接口或虚调用未命中 RTA），不得判删", null, null);
        }
        return CreateFinding(node, DeadCodeVerdicts.Dead,
            "全仓可达性不可达：未从入口/契约/装配/特性根到达，且非仅测试可达", null, null);
    }

    private static DeadCodeFinding CreateFinding(
        DeadCodeNode node, string verdict, string reason, string? rootId, string[]? path) => new() {
        Symbol = node.Id,
        DisplayName = node.DisplayName,
        Kind = node.Kind,
        Verdict = verdict,
        Reason = reason,
        Root = rootId,
        Path = path,
        Project = node.Project,
        FilePath = node.FilePath,
        Line = node.Line,
    };

    private sealed record RootMatch(int NodeId, DeadCodeRootInfo Info);

    private static RootMatch? FindRoot(
        Dictionary<int, int> parent, Dictionary<int, DeadCodeRootInfo> roots, int startIndex) {
        var current = startIndex;
        var guard = 0;
        while (parent.TryGetValue(current, out var previous) && previous >= 0 && guard <= parent.Count) {
            guard++;
            current = previous;
        }
        if (roots.TryGetValue(current, out var info)) return new RootMatch(current, info);
        return null;
    }

    private static string[]? BuildPath(DeadCodeGlobalGraph graph, Dictionary<int, int> parent, int startIndex) {
        if (!parent.ContainsKey(startIndex)) return null;
        var reversed = new List<int>();
        var current = startIndex;
        var guard = 0;
        while (guard <= parent.Count) {
            guard++;
            reversed.Add(current);
            if (!parent.TryGetValue(current, out var previous) || previous < 0) break;
            current = previous;
        }
        reversed.Reverse();
        return reversed.Select(i => graph.Nodes[i].Id).ToArray();
    }

    /// <summary>按符号键/显示名模糊查找节点。</summary>
    /// <param name="graph">全局图。</param>
    /// <param name="symbol">查询符号。</param>
    /// <returns>节点；未找到返回 null。</returns>
    public static DeadCodeNode? FindNode(DeadCodeGlobalGraph graph, string symbol) {
        if (string.IsNullOrWhiteSpace(symbol)) return null;
        var trimmed = symbol.Trim();
        var normalizedId = trimmed.StartsWith("M:", StringComparison.Ordinal) ? trimmed : "M:" + trimmed;
        foreach (var node in graph.Nodes) {
            if (node.IsExternal) continue;
            if (node.Id == trimmed || node.Id == normalizedId || node.DisplayName == trimmed) return node;
            if (node.DisplayName.StartsWith(trimmed + "(", StringComparison.Ordinal)) return node;
        }
        foreach (var node in graph.Nodes) {
            if (node.IsExternal) continue;
            if (node.Id.Contains(trimmed, StringComparison.Ordinal) ||
                node.DisplayName.Contains(trimmed, StringComparison.Ordinal)) return node;
        }
        return null;
    }

    /// <summary>生成 explain 解释结果。</summary>
    /// <param name="result">审计结果。</param>
    /// <param name="node">目标节点。</param>
    /// <returns>解释 DTO。</returns>
    public static DeadCodeExplainResult BuildExplain(DeadCodeAuditResult result, DeadCodeNode node) {
        var graph = result.Graph;
        var reach = result.Reachability;
        if (node.IsExternal) {
            return new DeadCodeExplainResult {
                Symbol = node.Id,
                DisplayName = node.DisplayName,
                Verdict = "external",
                Reason = "外部/元数据符号，不在分析范围内",
            };
        }
        var index = graph.IndexById[node.Id];
        if (reach.MainReachable.Contains(index)) return BuildProtectedExplain(graph, reach, node, index);
        if (reach.TestReachable.Contains(index)) return BuildTestOnlyExplain(graph, reach, node, index);
        var uncertainReach = ComputeUncertainReachable(graph, reach);
        var finding = node.IsCandidate
            ? ClassifyUnreachable(graph, uncertainReach.Contains(index), node)
            : CreateFinding(node, DeadCodeVerdicts.Dead, "非报告候选（构造函数/访问器/抽象/隐式或部分方法）", null, null);
        return new DeadCodeExplainResult {
            Symbol = node.Id,
            DisplayName = node.DisplayName,
            Verdict = finding.Verdict,
            Reason = finding.Reason,
            Root = finding.Root,
            Path = finding.Path,
        };
    }

    private static DeadCodeExplainResult BuildProtectedExplain(
        DeadCodeGlobalGraph graph, DeadCodeReachabilityResult reach, DeadCodeNode node, int index) {
        var root = FindRoot(reach.MainParent, graph.MainRoots, index);
        var path = BuildPath(graph, reach.MainParent, index);
        var reason = root?.Info is null ? "从保护根可达" : $"从保护根 {root.Info.Kind}:{root.Info.Detail} 可达";
        return new DeadCodeExplainResult {
            Symbol = node.Id,
            DisplayName = node.DisplayName,
            Verdict = DeadCodeVerdicts.Protected,
            Reason = reason,
            Root = root is null ? null : graph.Nodes[root.NodeId].Id,
            Path = path,
        };
    }

    private static DeadCodeExplainResult BuildTestOnlyExplain(
        DeadCodeGlobalGraph graph, DeadCodeReachabilityResult reach, DeadCodeNode node, int index) {
        var root = FindRoot(reach.TestParent, graph.TestRoots, index);
        var path = BuildPath(graph, reach.TestParent, index);
        var reason = root?.Info is null ? "仅测试根可达" : $"仅测试根可达（保护根 {root.Info.Kind}:{root.Info.Detail}）";
        return new DeadCodeExplainResult {
            Symbol = node.Id,
            DisplayName = node.DisplayName,
            Verdict = DeadCodeVerdicts.TestOnly,
            Reason = reason,
            Root = root is null ? null : graph.Nodes[root.NodeId].Id,
            Path = path,
        };
    }
}