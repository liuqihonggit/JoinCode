namespace Core.Agents.Coordinator;

/// <summary>DAG 校验错误项。</summary>
/// <param name="Code">机器可读错误码。</param>
/// <param name="Message">人类/模型可读说明。</param>
public sealed record SwarmDagValidationError(string Code, string Message);

/// <summary>DAG 校验结果 — <see cref="IsValid"/> 仅当错误列表为空。</summary>
public sealed class SwarmDagValidationResult {
    /// <summary>是否通过校验。</summary>
    public bool IsValid => Errors.Count == 0;
    /// <summary>错误列表（空表示通过）。</summary>
    public List<SwarmDagValidationError> Errors { get; } = [];
    /// <summary>拼接后的错误摘要。</summary>
    public string ErrorSummary => string.Join("; ", Errors.Select(e => $"{e.Code}: {e.Message}"));
}

/// <summary>
/// 蜂群节点 DAG 确定性校验器 — 主代理直接给出 <see cref="BeeNodeSpec"/> 节点表，蜂群只做 fail-closed 校验，
/// 不调用 Planner LLM，不做逐节点评估。
/// </summary>
public static class SwarmDagValidator {
    /// <summary>第一版允许的四类蜜蜂专长（复用现有 ExecutorVariant 值，不新增枚举值）。</summary>
    public static readonly FrozenSet<string> AllowedVariants = FrozenSet.Create(
        StringComparer.Ordinal,
        "code",
        "search",
        "explore",
        "verification");

    /// <summary>只读变体集合（不建 worktree，不得配置写/ctl 工具）。</summary>
    public static readonly FrozenSet<string> ReadOnlyVariants = FrozenSet.Create(
        StringComparer.Ordinal,
        "search",
        "explore",
        "verification");

    /// <summary>校验蜂群规格（默认最大 6 个节点）。</summary>
    /// <param name="spec">待校验规格。</param>
    /// <param name="maxBeesPerSwarm">单群最大节点数。</param>
    /// <returns>校验结果；调用方必须 fail-closed。</returns>
    public static SwarmDagValidationResult Validate(AtomicTaskSpec? spec, int maxBeesPerSwarm = 6) {
        var result = new SwarmDagValidationResult();
        if (spec is null) {
            result.Errors.Add(new("spec_null", "AtomicTaskSpec 不能为空"));
            return result;
        }

        ValidateSpecBasics(spec, maxBeesPerSwarm, result);
        if (spec.Nodes.Count == 0)
            return result;

        var byId = new Dictionary<string, BeeNodeSpec>(StringComparer.Ordinal);
        foreach (var node in spec.Nodes)
            ValidateNodeBasics(node, spec, byId, result);

        ValidateDependencies(spec.Nodes, byId, result);
        if (result.Errors.Any(e => e.Code is "duplicate_node_id" or "invalid_node_id" or "missing_dependency" or "self_dependency" or "empty_dependency" or "cycle" or "invalid_variant"))
            return result;

        ValidateWriteBoundaries(spec, result);
        return result;
    }

    /// <summary>解析节点最终变体：节点覆盖 → 蜂群默认 → code。</summary>
    public static string ResolveVariant(BeeNodeSpec node, AtomicTaskSpec spec) =>
        string.IsNullOrWhiteSpace(node.Variant)
            ? (string.IsNullOrWhiteSpace(spec.Variant) ? "code" : spec.Variant.Trim())
            : node.Variant.Trim();

    /// <summary>节点最终是否写蜂（code）。</summary>
    public static bool IsWriteVariant(string variant) => string.Equals(variant, "code", StringComparison.Ordinal);

    private static void ValidateSpecBasics(AtomicTaskSpec spec, int maxBeesPerSwarm, SwarmDagValidationResult result) {
        if (spec.Nodes.Count == 0)
            result.Errors.Add(new("empty_nodes", "nodes 不能为空，必须由主代理给出 1–6 个 BeeNodeSpec"));
        else if (maxBeesPerSwarm <= 0 || spec.Nodes.Count > maxBeesPerSwarm)
            result.Errors.Add(new("too_many_nodes", $"节点数 {spec.Nodes.Count} 超过单群上限 {maxBeesPerSwarm}"));
        if (spec.ScopeItems.Count == 0 || spec.ScopeItems.Any(string.IsNullOrWhiteSpace))
            result.Errors.Add(new("empty_scope_items", "scope_items 不能为空且不得含空项"));
        if (spec.AcceptanceItems.Count == 0 || spec.AcceptanceItems.Any(string.IsNullOrWhiteSpace))
            result.Errors.Add(new("empty_acceptance_items", "acceptance_items 至少 1 条且不得含空项"));
        if (spec.Boundaries is null)
            result.Errors.Add(new("missing_boundaries", "boundaries 不能为空"));
    }

    private static void ValidateNodeBasics(
        BeeNodeSpec node, AtomicTaskSpec spec, Dictionary<string, BeeNodeSpec> byId, SwarmDagValidationResult result) {
        if (string.IsNullOrWhiteSpace(node.Id) || !IsKebabCase(node.Id))
            result.Errors.Add(new("invalid_node_id", $"节点 id 必须是非空 kebab-case: '{node.Id}'"));
        else if (!byId.TryAdd(node.Id, node))
            result.Errors.Add(new("duplicate_node_id", $"节点 id 重复: '{node.Id}'"));

        if (string.IsNullOrWhiteSpace(node.Objective))
            result.Errors.Add(new("empty_objective", $"节点 '{node.Id}' 的 objective 不能为空"));
        if (string.IsNullOrWhiteSpace(node.Verification))
            result.Errors.Add(new("empty_verification", $"节点 '{node.Id}' 的 verification 不能为空"));

        var variant = ResolveVariant(node, spec);
        if (!AllowedVariants.Contains(variant))
            result.Errors.Add(new("invalid_variant", $"节点 '{node.Id}' 的 variant 非法: '{variant}'（允许 code/search/explore/verification）"));
    }

    private static void ValidateDependencies(
        List<BeeNodeSpec> nodes, Dictionary<string, BeeNodeSpec> byId, SwarmDagValidationResult result) {
        var edges = nodes
            .SelectMany(n => n.DependsOn.Select(dep => (NodeId: BeeNodeId.From(n.Id), Dependency: BeeNodeId.From(dep))))
            .ToList();
        foreach (var (nodeId, dep) in edges)
            ValidateDependencyEdge(nodeId, dep, byId, result);

        if (result.Errors.Any(e => e.Code is "missing_dependency" or "self_dependency" or "empty_dependency"))
            return;

        if (HasCycle(nodes, byId))
            result.Errors.Add(new("cycle", "depends_on 存在环"));
    }

    private static void ValidateDependencyEdge(
        BeeNodeId nodeId, BeeNodeId dep, Dictionary<string, BeeNodeSpec> byId, SwarmDagValidationResult result) {
        if (dep.IsEmpty) {
            result.Errors.Add(new("empty_dependency", $"节点 '{nodeId}' 含空 depends_on"));
            return;
        }
        if (dep == nodeId) {
            result.Errors.Add(new("self_dependency", $"节点 '{nodeId}' 不能依赖自身"));
            return;
        }
        if (!byId.ContainsKey(dep.Value))
            result.Errors.Add(new("missing_dependency", $"节点 '{nodeId}' 依赖不存在的节点 '{dep}'"));
    }

    /// <summary>Kahn 拓扑排序判环（迭代，无递归）。</summary>
    private static bool HasCycle(List<BeeNodeSpec> nodes, Dictionary<string, BeeNodeSpec> byId) {
        var inDegree = nodes.ToDictionary(n => n.Id, n => n.DependsOn.Count, StringComparer.Ordinal);
        var dependents = nodes
            .SelectMany(n => n.DependsOn.Select(dep => (Dep: dep, Node: n.Id)))
            .GroupBy(x => x.Dep, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Node).ToList(), StringComparer.Ordinal);
        var queue = new Queue<string>(inDegree.Where(kv => kv.Value == 0).Select(kv => kv.Key));
        var visited = 0;
        while (queue.Count > 0) {
            var current = queue.Dequeue();
            visited++;
            if (!dependents.TryGetValue(current, out var nextIds))
                continue;
            foreach (var nextId in nextIds) {
                var remaining = --inDegree[nextId];
                if (remaining == 0)
                    queue.Enqueue(nextId);
            }
        }
        return visited != nodes.Count;
    }

    private static void ValidateWriteBoundaries(AtomicTaskSpec spec, SwarmDagValidationResult result) {
        var swarmAllowed = spec.Boundaries.AllowedPaths;
        var swarmForbidden = spec.Boundaries.ForbiddenPaths;

        foreach (var pattern in swarmAllowed.Where(p => swarmForbidden.Any(f => SwarmPathMatcher.PatternsOverlap(p, f))))
            result.Errors.Add(new("allowed_forbidden_overlap", $"allowed_paths 与 forbidden_paths 互相覆盖: '{pattern}'"));

        var writeNodes = spec.Nodes.Where(n => IsWriteVariant(ResolveVariant(n, spec))).ToList();
        if (writeNodes.Count > 0 && swarmAllowed.Count == 0)
            result.Errors.Add(new("missing_allowed_paths", "含写蜂时 boundaries.allowed_paths 不能为空"));

        ValidateNodePathsWithinSwarm(writeNodes, swarmAllowed, result);
        ValidateParallelWritePaths(writeNodes, spec.Nodes, spec, result);
    }

    private static void ValidateNodePathsWithinSwarm(
        List<BeeNodeSpec> writeNodes, List<string> swarmAllowed, SwarmDagValidationResult result) {
        if (swarmAllowed.Count == 0)
            return;
        var offenders = writeNodes
            .SelectMany(n => n.AllowedPaths
                .Where(p => !swarmAllowed.Any(a => SwarmPathMatcher.IsPatternCovered(p, a)))
                .Select(p => (n.Id, Pattern: p)))
            .ToList();
        foreach (var (nodeId, pattern) in offenders)
            result.Errors.Add(new("node_path_out_of_boundary", $"节点 '{nodeId}' 的 allowed_paths 超出蜂群边界: '{pattern}'"));
    }

    private static void ValidateParallelWritePaths(
        List<BeeNodeSpec> writeNodes, List<BeeNodeSpec> allNodes, AtomicTaskSpec spec, SwarmDagValidationResult result) {
        var byId = allNodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        var pairs = writeNodes
            .SelectMany(a => writeNodes
                .Where(b => string.CompareOrdinal(a.Id, b.Id) < 0)
                .Select(b => (A: a, B: b)))
            .Where(p => !AreConnected(p.A, p.B, byId))
            .ToList();
        foreach (var (a, b) in pairs)
            ValidateWritePair(a, b, result);
    }

    private static void ValidateWritePair(BeeNodeSpec a, BeeNodeSpec b, SwarmDagValidationResult result) {
        if (a.AllowedPaths.Count == 0 || b.AllowedPaths.Count == 0) {
            result.Errors.Add(new("parallel_write_paths_required",
                $"无依赖关系的写蜂 '{a.Id}' 与 '{b.Id}' 必须各给显式的节点 allowed_paths（或排成依赖链）"));
            return;
        }
        if (a.AllowedPaths.Any(ap => b.AllowedPaths.Any(bp => SwarmPathMatcher.PatternsOverlap(ap, bp))))
            result.Errors.Add(new("parallel_write_paths_overlap",
                $"无依赖关系的写蜂 '{a.Id}' 与 '{b.Id}' 的节点 allowed_paths 相交"));
    }

    /// <summary>两节点是否在同一依赖链上（任一方可达另一方）。</summary>
    private static bool AreConnected(BeeNodeSpec a, BeeNodeSpec b, Dictionary<string, BeeNodeSpec> byId) =>
        Reaches(a, BeeNodeId.From(b.Id), byId) || Reaches(b, BeeNodeId.From(a.Id), byId);

    private static bool Reaches(BeeNodeSpec from, BeeNodeId targetId, Dictionary<string, BeeNodeSpec> byId) {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var frontier = new HashSet<string>(from.DependsOn, StringComparer.Ordinal);
        while (frontier.Count > 0) {
            if (frontier.Contains(targetId.Value))
                return true;
            seen.UnionWith(frontier);
            frontier = frontier
                .SelectMany(id => byId.TryGetValue(id, out var node) ? node.DependsOn : [])
                .Where(id => !seen.Contains(id))
                .ToHashSet(StringComparer.Ordinal);
        }
        return false;
    }

    private static bool IsKebabCase(string value) =>
        value.All(c => char.IsLower(c) || char.IsAsciiDigit(c) || c == '-')
        && value[0] != '-' && value[^1] != '-' && !value.Contains("--", StringComparison.Ordinal);
}
