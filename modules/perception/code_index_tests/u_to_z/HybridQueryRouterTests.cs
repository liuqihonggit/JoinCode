namespace JoinCode.CodeIndex.Tests;

public sealed class HybridQueryRouterTests : IDisposable {

    private static readonly CodeIndexHyperParams HP = CodeIndexHyperParams.FromEnvironment();
    private readonly InMemoryIndexStore _store;
    private readonly SymbolSearcher _searcher;
    private readonly EmbeddingIndex _embeddingIndex;
    private readonly HybridQueryRouter _router;
    private bool _disposed;

    public HybridQueryRouterTests() {
        _store = new InMemoryIndexStore();
        _searcher = new SymbolSearcher(_store);
        _embeddingIndex = new EmbeddingIndex(
            new FakeEmbeddingModel(8),
            new BruteForceAnn(),
            TestFileSystem.Current,
            embedBatchSize: HP.EmbedBatchSize);
        _router = new HybridQueryRouter(_embeddingIndex, _searcher);
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        _store?.Dispose();
        _embeddingIndex.Dispose();
    }

    [Fact]
    public async Task SearchAsync_TopKZero_ReturnsEmpty() {
        var result = await _router.SearchAsync("query", 0, CancellationToken.None);
        Assert.Empty(result.SemanticResults);
        Assert.Empty(result.SymbolResults);
        Assert.Equal("empty", result.UsedStrategy);
    }

    [Fact]
    public async Task SearchAsync_SymbolQuery_UsesSymbolStrategy() {
        var result = await _router.SearchAsync("Foo.Bar", 5, CancellationToken.None);
        Assert.Equal(QueryKind.Symbol, result.ClassifiedKind);
        Assert.Equal("symbol", result.UsedStrategy);
        Assert.Empty(result.SemanticResults);
    }

    [Fact]
    public async Task SearchAsync_SemanticQuery_EmbeddingNotReady_FallsBackToSymbol() {
        var result = await _router.SearchAsync("how to handle file upload", 5, CancellationToken.None);
        Assert.Equal(QueryKind.Semantic, result.ClassifiedKind);
        Assert.Equal("fallback", result.UsedStrategy);
    }

    [Fact]
    public async Task SearchAsync_WithoutEmbedding_SemanticFallsBack() {
        var router = new HybridQueryRouter(null, _searcher);
        var result = await router.SearchAsync("find similar code", 5, CancellationToken.None);
        Assert.Equal("fallback", result.UsedStrategy);
    }

    [Fact]
    public async Task SearchAsync_HybridQuery_UsesHybridStrategy() {
        var result = await _router.SearchAsync("who calls the Foo.Bar method that handles upload", 5, CancellationToken.None);
        Assert.Equal(QueryKind.Hybrid, result.ClassifiedKind);
        Assert.Equal("hybrid", result.UsedStrategy);
    }

    [Fact]
    public async Task SearchAsync_WithReadyEmbedding_ReturnsSemanticResults() {
        var chunk = new ChunkInfo {
            ChunkId = ChunkId.From("c1"),
            SymbolFqn = "Test.Foo",
            Kind = SymbolKind.Method,
            FilePath = "test.cs",
            StartLine = 1,
            EndLine = 5,
            LanguageId = "c-sharp",
            ContentHash = "h1",
            SourceText = "void Foo() {}"
        };
        await _embeddingIndex.IndexChunksAsync([chunk], CancellationToken.None);

        var result = await _router.SearchAsync("find similar code to Foo", 5, CancellationToken.None);

        Assert.NotEmpty(result.SemanticResults);
    }

    [Fact]
    public void RoutingData_Default_LoadsRoutesAndFallbackOrder() {
        var data = QueryRoutingData.Default;

        data.RouteByKind[QueryKind.Symbol].Should().Be("symbol-only");
        data.RouteByKind[QueryKind.Semantic].Should().Be("semantic-with-fallback");
        data.RouteByKind[QueryKind.Hybrid].Should().Be("hybrid");
        data.FallbackOrder.Should().Equal("vector", "symbol");
    }

    [Fact]
    public void RoutingData_Parse_InvalidConfigs_FailFast() {
        var valid = "schema_version: 1\nroute_by_kind:\n  symbol: symbol-only\n  semantic: semantic-with-fallback\n  hybrid: hybrid\nfallback_order:\n  - vector\n  - symbol\n";
        var cases = new[] {
            valid.Replace("schema_version: 1", "schema_version: 2"),
            valid.Replace("  hybrid: hybrid\n", ""),
            valid.Replace("  hybrid: hybrid", "  hybrid: magic"),
            valid.Replace("  symbol: symbol-only", "  unknown: symbol-only"),
            valid.Replace("  hybrid: hybrid\n", "  hybrid: hybrid\n  hybrid: hybrid\n"),
            valid.Replace("  - symbol\n", ""),
            valid.Replace("  - symbol\n", "  - symbol\n  - symbol\n"),
            valid.Replace("  - symbol\n", "  - magic\n"),
        };
        foreach (var yaml in cases) {
            Action act = () => QueryRoutingData.Parse(yaml, "test");
            act.Should().Throw<InvalidOperationException>();
        }
    }

    [Fact]
    public async Task SearchWithTraceAsync_SemanticNotReady_RecordsUnavailableThenSymbolFallback() {
        var execution = await _router.SearchWithTraceAsync("how to handle file upload", 5, CancellationToken.None);

        execution.Result.ClassifiedKind.Should().Be(QueryKind.Semantic);
        execution.Result.UsedStrategy.Should().Be("fallback");
        execution.Trace.Select(t => t.Engine).Should().Equal("vector", "symbol");
        execution.Trace[0].Outcome.Should().Be("unavailable");
        execution.Trace[0].Reason.Should().Contain("index-status");
    }

    [Fact]
    public async Task SearchWithTraceAsync_SymbolSearcherThrows_RecordsFailedInsteadOfSilentEmpty() {
        var router = new HybridQueryRouter(null, new ThrowingSymbolSearcher());

        var execution = await router.SearchWithTraceAsync("Foo.Bar", 5, CancellationToken.None);

        execution.Result.UsedStrategy.Should().Be("symbol");
        execution.Result.SymbolResults.Should().BeEmpty();
        var trace = execution.Trace.Should().ContainSingle().Subject;
        trace.Outcome.Should().Be("failed");
        trace.Reason.Should().Contain("InvalidOperationException");
    }

    [Fact]
    public async Task SearchWithTraceAsync_ConfiguredRouteOverride_DispatchesNamedHandler() {
        var yaml = "schema_version: 1\nroute_by_kind:\n  symbol: symbol-only\n  semantic: symbol-only\n  hybrid: hybrid\nfallback_order:\n  - vector\n  - symbol\n";
        var data = QueryRoutingData.Parse(yaml, "test");
        var router = new HybridQueryRouter(null, _searcher, null, null, data);

        var execution = await router.SearchWithTraceAsync("how to handle file upload", 5, CancellationToken.None);

        execution.Result.UsedStrategy.Should().Be("symbol");
        execution.Trace.Should().ContainSingle().Which.Route.Should().Be("symbol-only");
    }

    private sealed class ThrowingSymbolSearcher : ISymbolSearcher {
        public Task<SearchResult<SymbolInfo>> SearchAsync(string query, CancellationToken ct) =>
            throw new InvalidOperationException("symbol index unavailable");
        public Task<SearchResult<SymbolInfo>> SearchByKindAsync(SymbolKind kind, CancellationToken ct) =>
            throw new InvalidOperationException("symbol index unavailable");
        public Task<SymbolInfo?> FindDefinitionAsync(string symbolName, CancellationToken ct) =>
            throw new InvalidOperationException("symbol index unavailable");
        public Task<IReadOnlyList<SymbolInfo>> FindReferencesAsync(string symbolName, CancellationToken ct) =>
            throw new InvalidOperationException("symbol index unavailable");
        public Task<SearchResult<SymbolInfo>> SearchByPatternAsync(string pattern, int maxResults, CancellationToken ct) =>
            throw new InvalidOperationException("symbol index unavailable");
    }
}
