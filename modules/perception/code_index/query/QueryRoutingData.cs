namespace JoinCode.CodeIndex.Query;

/// <summary>
/// 查询路由配置 — 严格加载内嵌 <c>query_routing.yml</c>：查询类型到路由处理器映射与降级引擎顺序。
/// </summary>
internal sealed class QueryRoutingData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.CodeIndex.query_routing.yml";

    private static readonly Lazy<QueryRoutingData> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly FrozenSet<string> KnownHandlers = new[] {
        "symbol-only", "semantic-with-fallback", "hybrid",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> KnownEngines = new[] { "vector", "symbol" }.ToFrozenSet(StringComparer.Ordinal);

    private QueryRoutingData(FrozenDictionary<QueryKind, string> routeByKind, IReadOnlyList<string> fallbackOrder) {
        RouteByKind = routeByKind;
        FallbackOrder = fallbackOrder;
    }

    /// <summary>内嵌默认配置。</summary>
    internal static QueryRoutingData Default => Shared.Value;

    /// <summary>查询类型到具名路由处理器的映射。</summary>
    internal FrozenDictionary<QueryKind, string> RouteByKind { get; }

    /// <summary>语义路由的引擎降级顺序。</summary>
    internal IReadOnlyList<string> FallbackOrder { get; }

    private static QueryRoutingData Load() {
        var assembly = typeof(QueryRoutingData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[QUERY-ROUTING-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>解析结果。</returns>
    internal static QueryRoutingData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        if (SimpleYaml.RequireScalar(root, "schema_version", source) != "1") {
            throw SimpleYaml.Fail(source, root, "schema_version 必须为 1");
        }
        var routeByKind = ParseRoutes(root, source);
        var fallbackOrder = ParseFallbackOrder(root, source);
        return new QueryRoutingData(routeByKind, fallbackOrder);
    }

    private static FrozenDictionary<QueryKind, string> ParseRoutes(YamlMappingNode root, string source) {
        var mapping = SimpleYaml.TryGetMapping(root, "route_by_kind", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'route_by_kind'");
        var entries = SimpleYaml.GetScalarEntries(mapping, "route_by_kind", source);
        var routes = new Dictionary<QueryKind, string>();
        foreach (var (key, value) in entries) {
            if (!Enum.TryParse<QueryKind>(key, ignoreCase: true, out var kind) || !Enum.IsDefined(kind)) {
                throw SimpleYaml.Fail(source, mapping, $"route_by_kind 含未知查询类型 '{key}'");
            }
            if (!KnownHandlers.Contains(value)) {
                throw SimpleYaml.Fail(source, mapping, $"route_by_kind.{key} 含未知路由处理器 '{value}'");
            }
            if (!routes.TryAdd(kind, value)) {
                throw SimpleYaml.Fail(source, mapping, $"route_by_kind 查询类型重复 '{key}'");
            }
        }
        foreach (var kind in Enum.GetValues<QueryKind>()) {
            if (!routes.ContainsKey(kind)) {
                throw SimpleYaml.Fail(source, mapping, $"route_by_kind 缺少查询类型 '{kind}'");
            }
        }
        return routes.ToFrozenDictionary();
    }

    private static IReadOnlyList<string> ParseFallbackOrder(YamlMappingNode root, string source) {
        var order = SimpleYaml.GetScalarList(root, "fallback_order", source);
        if (order.Count != KnownEngines.Count) {
            throw SimpleYaml.Fail(source, root, "fallback_order 必须恰好包含 vector 与 symbol 各一次");
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var engine in order) {
            if (!KnownEngines.Contains(engine)) {
                throw SimpleYaml.Fail(source, root, $"fallback_order 含未知搜索引擎 '{engine}'");
            }
            if (!seen.Add(engine)) {
                throw SimpleYaml.Fail(source, root, $"fallback_order 引擎重复 '{engine}'");
            }
        }
        return order.ToList();
    }
}