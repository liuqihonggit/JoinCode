namespace JoinCode.CodeIndex.Query;

/// <summary>单次查询路由尝试轨迹。</summary>
/// <param name="Route">路由处理器名。</param>
/// <param name="Engine">搜索引擎名（vector/symbol）。</param>
/// <param name="Outcome">结果：success/empty/unavailable/failed。</param>
/// <param name="Reason">不可用或失败原因。</param>
internal sealed record QueryRouteTrace(string Route, string Engine, string Outcome, string? Reason);

/// <summary>单引擎查询尝试结果。</summary>
/// <param name="Engine">引擎名。</param>
/// <param name="Outcome">结果：success/empty/unavailable/failed。</param>
/// <param name="SemanticResults">向量结果。</param>
/// <param name="SymbolResults">符号结果。</param>
/// <param name="Reason">不可用或失败原因。</param>
internal sealed record QueryEngineAttempt(
    string Engine,
    string Outcome,
    IReadOnlyList<ChunkSearchResult> SemanticResults,
    IReadOnlyList<SymbolInfo> SymbolResults,
    string? Reason) {
    /// <summary>是否成功返回非空结果。</summary>
    internal bool IsSuccess => Outcome == "success";
}

/// <summary>路由执行结果（含轨迹）。</summary>
/// <param name="Result">搜索结果。</param>
/// <param name="Trace">路由尝试轨迹。</param>
internal sealed record QueryRouteExecution(HybridQueryResult Result, IReadOnlyList<QueryRouteTrace> Trace);

/// <summary>具名查询引擎。</summary>
internal interface IQueryEngine {
    /// <summary>引擎名。</summary>
    string Name { get; }
    /// <summary>执行查询并把异常/不可用转为显式结果。</summary>
    Task<QueryEngineAttempt> SearchAsync(string query, int topK, CancellationToken ct);
}

/// <summary>向量查询引擎：索引缺失/未就绪/异常/空结果均显式归类。</summary>
internal sealed class VectorQueryEngine(EmbeddingIndex? embeddingIndex) : IQueryEngine {
    /// <inheritdoc />
    public string Name => "vector";

    /// <inheritdoc />
    public async Task<QueryEngineAttempt> SearchAsync(string query, int topK, CancellationToken ct) {
        if (embeddingIndex is null) {
            return Empty("unavailable", "embedding-index-missing");
        }
        if (embeddingIndex.Status != IndexStatus.Ready && embeddingIndex.Status != IndexStatus.Partial) {
            return Empty("unavailable", $"index-status:{embeddingIndex.Status}");
        }
        try {
            var results = await embeddingIndex.SearchAsync(query, topK, ct).ConfigureAwait(false);
            return results.Count > 0
                ? new QueryEngineAttempt(Name, "success", results, [], null)
                : Empty("empty", "no-semantic-match");
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            return Empty("failed", $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private QueryEngineAttempt Empty(string outcome, string reason) =>
        new(Name, outcome, [], [], reason);
}

/// <summary>符号查询引擎：异常转为显式失败轨迹而非静默空结果。</summary>
internal sealed class SymbolQueryEngine(ISymbolSearcher symbolSearcher) : IQueryEngine {
    /// <inheritdoc />
    public string Name => "symbol";

    /// <inheritdoc />
    public async Task<QueryEngineAttempt> SearchAsync(string query, int topK, CancellationToken ct) {
        try {
            var result = await symbolSearcher.SearchAsync(query, ct).ConfigureAwait(false);
            return result.Items.Count > 0
                ? new QueryEngineAttempt(Name, "success", [], result.Items, null)
                : new QueryEngineAttempt(Name, "empty", [], [], "no-symbol-match");
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            return new QueryEngineAttempt(Name, "failed", [], [], $"{ex.GetType().Name}: {ex.Message}");
        }
    }
}

/// <summary>具名查询路由处理器。</summary>
internal interface IQueryRouteHandler {
    /// <summary>处理器名。</summary>
    string Name { get; }
    /// <summary>执行路由并产出租略轨迹。</summary>
    Task<QueryRouteExecution> ExecuteAsync(string query, int topK, QueryKind kind, CancellationToken ct);
}

/// <summary>仅符号路由。</summary>
internal sealed class SymbolOnlyRouteHandler(IQueryEngine symbolEngine) : IQueryRouteHandler {
    /// <inheritdoc />
    public string Name => "symbol-only";

    /// <inheritdoc />
    public async Task<QueryRouteExecution> ExecuteAsync(string query, int topK, QueryKind kind, CancellationToken ct) {
        var attempt = await symbolEngine.SearchAsync(query, topK, ct).ConfigureAwait(false);
        var trace = new[] { new QueryRouteTrace(Name, attempt.Engine, attempt.Outcome, attempt.Reason) };
        var result = new HybridQueryResult {
            SemanticResults = [],
            SymbolResults = attempt.SymbolResults,
            ClassifiedKind = kind,
            UsedStrategy = "symbol",
        };
        return new QueryRouteExecution(result, trace);
    }
}

/// <summary>语义路由：按配置的引擎降级链短路，首个非空成功结果生效，否则兜底符号结果。</summary>
internal sealed class SemanticFallbackRouteHandler(IReadOnlyList<IQueryEngine> fallbackEngines) : IQueryRouteHandler {
    /// <inheritdoc />
    public string Name => "semantic-with-fallback";

    /// <inheritdoc />
    public async Task<QueryRouteExecution> ExecuteAsync(string query, int topK, QueryKind kind, CancellationToken ct) {
        var trace = new List<QueryRouteTrace>(fallbackEngines.Count);
        foreach (var engine in fallbackEngines) {
            var attempt = await engine.SearchAsync(query, topK, ct).ConfigureAwait(false);
            trace.Add(new QueryRouteTrace(Name, attempt.Engine, attempt.Outcome, attempt.Reason));
            if (!attempt.IsSuccess) continue;
            var result = attempt.Engine == "vector"
                ? SemanticResult(attempt.SemanticResults, kind, "vector")
                : FallbackResult(attempt.SymbolResults, kind);
            return new QueryRouteExecution(result, trace);
        }
        return new QueryRouteExecution(FallbackResult([], kind), trace);
    }

    private static HybridQueryResult SemanticResult(IReadOnlyList<ChunkSearchResult> semantic, QueryKind kind, string strategy) => new() {
        SemanticResults = semantic,
        SymbolResults = [],
        ClassifiedKind = kind,
        UsedStrategy = strategy,
    };

    private static HybridQueryResult FallbackResult(IReadOnlyList<SymbolInfo> symbols, QueryKind kind) => new() {
        SemanticResults = [],
        SymbolResults = symbols,
        ClassifiedKind = kind,
        UsedStrategy = "fallback",
    };
}

/// <summary>混合路由：并发执行配置的全部引擎，单路失败不影响另一路并记录轨迹。</summary>
internal sealed class HybridRouteHandler(IReadOnlyList<IQueryEngine> engines) : IQueryRouteHandler {
    /// <inheritdoc />
    public string Name => "hybrid";

    /// <inheritdoc />
    public async Task<QueryRouteExecution> ExecuteAsync(string query, int topK, QueryKind kind, CancellationToken ct) {
        var tasks = engines.Select(engine => engine.SearchAsync(query, topK, ct)).ToList();
        var attempts = await Task.WhenAll(tasks).ConfigureAwait(false);
        var trace = attempts.Select(a => new QueryRouteTrace(Name, a.Engine, a.Outcome, a.Reason)).ToList();
        IReadOnlyList<ChunkSearchResult> semantic = [];
        IReadOnlyList<SymbolInfo> symbols = [];
        foreach (var attempt in attempts) {
            if (attempt.Engine == "vector") semantic = attempt.SemanticResults;
            if (attempt.Engine == "symbol") symbols = attempt.SymbolResults;
        }
        var result = new HybridQueryResult {
            SemanticResults = semantic,
            SymbolResults = symbols,
            ClassifiedKind = kind,
            UsedStrategy = "hybrid",
        };
        return new QueryRouteExecution(result, trace);
    }
}

/// <summary>查询路由具名链构建。</summary>
internal static class QueryRouteChain {
    /// <summary>按配置构建引擎与路由处理器分派表。</summary>
    /// <param name="data">路由配置。</param>
    /// <param name="embeddingIndex">向量索引。</param>
    /// <param name="symbolSearcher">符号搜索器。</param>
    /// <returns>路由处理器分派表。</returns>
    internal static FrozenDictionary<QueryKind, IQueryRouteHandler> Build(
        QueryRoutingData data,
        EmbeddingIndex? embeddingIndex,
        ISymbolSearcher symbolSearcher) {
        var vector = new VectorQueryEngine(embeddingIndex);
        var symbol = new SymbolQueryEngine(symbolSearcher);
        var engines = data.FallbackOrder.Select(name => name switch {
            "vector" => (IQueryEngine)vector,
            "symbol" => symbol,
            _ => throw new InvalidOperationException($"[QUERY-ROUTING] 未知搜索引擎 '{name}'"),
        }).ToList();
        var handlers = new IQueryRouteHandler[] {
            new SymbolOnlyRouteHandler(symbol),
            new SemanticFallbackRouteHandler(engines),
            new HybridRouteHandler(engines),
        }.ToDictionary(h => h.Name, StringComparer.Ordinal);
        var dispatch = new Dictionary<QueryKind, IQueryRouteHandler>();
        foreach (var (kind, handlerName) in data.RouteByKind) {
            if (!handlers.TryGetValue(handlerName, out var handler)) {
                throw new InvalidOperationException($"[QUERY-ROUTING] 未知路由处理器 '{handlerName}'");
            }
            dispatch[kind] = handler;
        }
        return dispatch.ToFrozenDictionary();
    }
}