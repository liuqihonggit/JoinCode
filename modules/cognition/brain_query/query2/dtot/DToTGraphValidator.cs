namespace Core.Query.DToT;

/// <summary>
/// 状态机图加载期校验器 — 五条规则，任一不满足即 fail-closed（DSG055 §8.2）。
/// <list type="number">
/// <item>entry 节点存在，所有 <c>to</c> 目标存在或为保留字；</item>
/// <item>每条 <c>when.fact</c> 必须在该节点或其祖先的 <c>outputs</c> 中声明；</item>
/// <item>枚举型 fact 的转移必须覆盖全部取值（或存在兜底转移）；</item>
/// <item>回边计数 ≤ 1；</item>
/// <item>移除回边后图无环。</item>
/// </list>
/// </summary>
internal static class DToTGraphValidator {
    /// <summary>已知枚举型事实及其取值域 — 用于穷尽性检查。</summary>
    private static readonly FrozenDictionary<string, string[]> EnumDomains =
        new Dictionary<string, string[]>(StringComparer.Ordinal) {
            ["task_signal"] = ["task", "non_task"],
            ["completion_verdict"] = ["absent", "partial", "fully"],
            ["intent_kind"] = ["purpose", "defect", "requirement_change"],
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// 校验图定义。
    /// </summary>
    /// <param name="graph">待校验的图。</param>
    /// <param name="source">来源标识（错误定位用）。</param>
    /// <exception cref="InvalidOperationException">任一规则不满足。</exception>
    public static void Validate(DToTGraph graph, string source) {
        ArgumentNullException.ThrowIfNull(graph);

        // 规则 1：entry 存在 + 所有目标可解析
        if (!graph.Nodes.ContainsKey(graph.Entry)) {
            throw SimpleYaml.Fail(source, null, $"[DTOT-GRAPH-ENTRY] entry 节点不存在: '{graph.Entry}'");
        }

        ValidateHandlersRegistered(graph, source);
        ValidateTransitionTargets(graph, source);

        // 规则 4/5：回边 ≤ 1，且移除回边后无环
        var backEdges = FindBackEdges(graph);
        if (backEdges.Count > 1) {
            throw SimpleYaml.Fail(source, null,
                $"[DTOT-GRAPH-BACKEDGE] 回边数量 {backEdges.Count} 超过上限 1: {string.Join(", ", backEdges.Select(edge => $"{edge.From}->{edge.To}"))}");
        }

        ValidateFactSources(graph, source);
        ValidateEnumCoverage(graph, source);
    }

    // 规则 0：每个节点的 handler 必须已注册（新增节点不只是加 yml，还要有行为实现）
    private static void ValidateHandlersRegistered(DToTGraph graph, string source) {
        foreach (var node in graph.Nodes.Values) {
            if (!DToTNodeHandlers.TryGet(node.Handler, out _)) {
                throw SimpleYaml.Fail(source, null,
                    $"[DTOT-GRAPH-HANDLER] 节点 '{node.Id}' 的 handler '{node.Handler}' 未注册；已注册: {string.Join(", ", DToTNodeHandlers.Names)}");
            }
        }
    }

    private static void ValidateTransitionTargets(DToTGraph graph, string source) {
        foreach (var node in graph.Nodes.Values) {
            foreach (var transition in node.Transitions) {
                if (!DToTReservedTargets.All.Contains(transition.To) && !graph.Nodes.ContainsKey(transition.To)) {
                    throw SimpleYaml.Fail(source, null,
                        $"[DTOT-GRAPH-TARGET] 节点 '{node.Id}' 的转移目标不存在: '{transition.To}'");
                }
            }
        }
    }

    // 规则 2：fact 来源可追溯
    private static void ValidateFactSources(DToTGraph graph, string source) {
        var ancestors = BuildAncestors(graph);
        foreach (var node in graph.Nodes.Values) {
            var available = new HashSet<string>(node.Outputs, StringComparer.Ordinal);
            if (ancestors.TryGetValue(node.Id, out var nodeAncestors)) {
                foreach (var ancestorId in nodeAncestors) {
                    available.UnionWith(graph.Nodes[ancestorId].Outputs);
                }
            }

            foreach (var transition in node.Transitions) {
                if (!available.Contains(transition.When.Fact)) {
                    throw SimpleYaml.Fail(source, null,
                        $"[DTOT-GRAPH-FACT] 节点 '{node.Id}' 引用了未声明的事实 '{transition.When.Fact}'（该节点与祖先的 outputs 都没有它）");
                }
            }
        }
    }

    // 规则 3：枚举穷尽性
    private static void ValidateEnumCoverage(DToTGraph graph, string source) {
        foreach (var node in graph.Nodes.Values) {
            var hasFallback = node.Transitions.Any(transition =>
                transition.When.Op is PredicateOp.Exists or PredicateOp.NotExists);
            if (hasFallback) {
                continue;
            }

            foreach (var (fact, domain) in EnumDomains) {
                var referenced = CollectReferencedValues(node, fact);
                if (referenced.Count == 0) {
                    continue;
                }

                var missing = domain.Where(value => !referenced.Contains(value)).ToArray();
                if (missing.Length > 0) {
                    throw SimpleYaml.Fail(source, null,
                        $"[DTOT-GRAPH-ENUM] 节点 '{node.Id}' 对事实 '{fact}' 的转移未覆盖取值 [{string.Join(", ", missing)}]，且没有兜底转移");
                }
            }
        }
    }

    private static HashSet<string> CollectReferencedValues(DToTNode node, string fact) {
        var referenced = new HashSet<string>(StringComparer.Ordinal);
        foreach (var transition in node.Transitions.Where(t => string.Equals(t.When.Fact, fact, StringComparison.Ordinal))) {
            if (transition.When.Op == PredicateOp.Eq && transition.When.Value.Kind == FactKind.String) {
                referenced.Add(transition.When.Value.StringValue);
            } else if (transition.When.Op == PredicateOp.In && transition.When.Value.Kind == FactKind.StringArray) {
                referenced.UnionWith(transition.When.Value.Items);
            }
        }
        return referenced;
    }

    /// <summary>找出所有回边（目标为当前 DFS 栈上的祖先节点）。</summary>
    private static List<(string From, string To)> FindBackEdges(DToTGraph graph) {
        var backEdges = new List<(string From, string To)>();
        var state = new Dictionary<string, int>(StringComparer.Ordinal); // 0=未访问 1=栈上 2=完成

        foreach (var root in graph.Nodes.Keys) {
            if (state.ContainsKey(root)) continue;

            var frames = new Stack<(NodeId NodeId, IEnumerator<string> Targets)>();
            state[root] = 1;
            frames.Push((NodeId.From(root), GetTargets(graph, NodeId.From(root))));

            while (frames.Count > 0) {
                var frame = frames.Peek();
                if (!frame.Targets.MoveNext()) {
                    state[frame.NodeId.Value] = 2;
                    frames.Pop();
                    frame.Targets.Dispose();
                    continue;
                }

                var to = frame.Targets.Current;
                state.TryGetValue(to, out var targetState);
                if (targetState == 0) {
                    state[to] = 1;
                    frames.Push((NodeId.From(to), GetTargets(graph, NodeId.From(to))));
                } else if (targetState == 1) {
                    backEdges.Add((frame.NodeId.Value, to));
                }
            }
        }

        return backEdges;

        static IEnumerator<string> GetTargets(DToTGraph g, NodeId nodeId) =>
            g.Nodes[nodeId.Value].Transitions
                .Where(t => !DToTReservedTargets.All.Contains(t.To))
                .Select(t => t.To)
                .GetEnumerator();
    }

    /// <summary>构建每个节点的祖先集合（含间接祖先，经全部边）。</summary>
    private static Dictionary<string, HashSet<string>> BuildAncestors(DToTGraph graph) {
        var predecessors = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes.Values) {
            foreach (var transition in node.Transitions) {
                if (DToTReservedTargets.All.Contains(transition.To)) {
                    continue;
                }

                if (!predecessors.TryGetValue(transition.To, out var set)) {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    predecessors[transition.To] = set;
                }
                set.Add(node.Id);
            }
        }

        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var nodeId in graph.Nodes.Keys) {
            var ancestors = new HashSet<string>(StringComparer.Ordinal);
            var stack = new Stack<string>();
            if (predecessors.TryGetValue(nodeId, out var direct)) {
                foreach (var id in direct) {
                    stack.Push(id);
                }
            }

            while (stack.Count > 0) {
                var current = stack.Pop();
                if (!ancestors.Add(current)) {
                    continue;
                }

                if (predecessors.TryGetValue(current, out var parents)) {
                    foreach (var parent in parents) {
                        stack.Push(parent);
                    }
                }
            }

            result[nodeId] = ancestors;
        }
        return result;
    }
}
