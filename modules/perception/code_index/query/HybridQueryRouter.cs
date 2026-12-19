namespace JoinCode.CodeIndex.Query;

/// <summary>
/// 混合查询路由 — 查询分类 + 具名路由处理器 + 配置化降级链。
/// <para>路由映射与语义降级引擎顺序来自内嵌 <c>query_routing.yml</c>，由 <see cref="QueryRoutingData"/> 严格解析。</para>
/// <para>向量不可用、为空或异常时按配置链降级到符号搜索，并把每次引擎尝试写入轨迹与日志。</para>
/// </summary>
public sealed class HybridQueryRouter {

    private readonly EmbeddingIndex? _embeddingIndex;
    private readonly ISymbolSearcher _symbolSearcher;
    private readonly QueryClassifier _classifier;
    private readonly ILogger<HybridQueryRouter>? _logger;
    private readonly QueryRoutingData _data;
    private readonly FrozenDictionary<QueryKind, IQueryRouteHandler> _routes;

    /// <summary>
    /// 构造混合查询路由。
    /// </summary>
    /// <param name="embeddingIndex">向量嵌入索引（可选，null 时降级到符号搜索）。</param>
    /// <param name="symbolSearcher">符号搜索器（必需，降级兜底）。</param>
    /// <param name="classifier">查询分类器（可选，默认创建）。</param>
    /// <param name="logger">可选日志器。</param>
    public HybridQueryRouter(
        EmbeddingIndex? embeddingIndex,
        ISymbolSearcher symbolSearcher,
        QueryClassifier? classifier = null,
        ILogger<HybridQueryRouter>? logger = null)
        : this(embeddingIndex, symbolSearcher, classifier, logger, QueryRoutingData.Default) { }

    internal HybridQueryRouter(
        EmbeddingIndex? embeddingIndex,
        ISymbolSearcher symbolSearcher,
        QueryClassifier? classifier,
        ILogger<HybridQueryRouter>? logger,
        QueryRoutingData data) {
        ArgumentNullException.ThrowIfNull(symbolSearcher);
        _embeddingIndex = embeddingIndex;
        _symbolSearcher = symbolSearcher;
        _classifier = classifier ?? new QueryClassifier();
        _logger = logger;
        _data = data;
        _routes = QueryRouteChain.Build(data, embeddingIndex, symbolSearcher);
    }

    /// <summary>
    /// 混合搜索 — 分类查询并路由到合适的搜索引擎。
    /// </summary>
    /// <param name="query">查询文本。</param>
    /// <param name="topK">每路结果数上限。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>混合查询结果，含语义和符号两路结果。</returns>
    public async Task<HybridQueryResult> SearchAsync(string query, int topK, CancellationToken ct) {
        var execution = await SearchWithTraceAsync(query, topK, ct).ConfigureAwait(false);
        return execution.Result;
    }

    internal async Task<QueryRouteExecution> SearchWithTraceAsync(string query, int topK, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(query);
        var kind = _classifier.Classify(query);
        if (topK <= 0) {
            var empty = new HybridQueryResult {
                SemanticResults = [],
                SymbolResults = [],
                ClassifiedKind = kind,
                UsedStrategy = "empty",
            };
            return new QueryRouteExecution(empty, [new QueryRouteTrace("empty", "none", "empty", "topK<=0")]);
        }

        if (!_routes.TryGetValue(kind, out var route)) {
            throw new InvalidOperationException($"[QUERY-ROUTING] 未配置查询类型 '{kind}' 的路由处理器");
        }

        var execution = await route.ExecuteAsync(query, topK, kind, ct).ConfigureAwait(false);
        LogFailedAttempts(execution.Trace);
        return execution;
    }

    private void LogFailedAttempts(IReadOnlyList<QueryRouteTrace> trace) {
        foreach (var item in trace) {
            if (item.Outcome == "failed") {
                _logger?.LogWarning("[QUERY-ROUTING] 路由 {Route} 的引擎 {Engine} 查询失败已记录并继续链路: {Reason}", item.Route, item.Engine, item.Reason);
            }
        }
    }
}