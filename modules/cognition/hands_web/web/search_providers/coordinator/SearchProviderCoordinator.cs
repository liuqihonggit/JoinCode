namespace Services.Web;

/// <summary>搜索调度单次尝试轨迹。</summary>
internal sealed record SearchAttemptTrace(string Provider, string Outcome, string? Reason = null);

/// <summary>带调度轨迹的搜索结果。</summary>
internal sealed record SearchExecutionResult(WebSearchResult Result, IReadOnlyList<SearchAttemptTrace> Trace);

/// <summary>
/// 多搜索引擎供应商调度器 — 按 <c>search_providers.yml</c> 声明的顺序遍历可用供应商，
/// 第一个 <see cref="SearchProviderResult.Success"/> 即返回；全失败时聚合错误消息并输出调度轨迹。
/// 纵深防御：兜底供应商（<see cref="SubAgentSearchProvider"/>，最后顺位，IsAvailable 永真）保证最后防线。
/// </summary>
public sealed partial class SearchProviderCoordinator : ServiceEntity, ISearchProviderCoordinator {
    private readonly ImmutableArray<ISearchProvider> _orderedProviders;
    private readonly ImmutableArray<string> _unresolvedConfiguredProviders = ImmutableArray<string>.Empty;
    private readonly ITelemetryService? _telemetryService;
    private readonly ILogger<SearchProviderCoordinator>? _logger;

    /// <summary>
    /// 初始化 <see cref="SearchProviderCoordinator"/> 实例。
    /// </summary>
    /// <param name="providers">搜索引擎供应商集合，由 DI 注入。先按配置链排序，未列出的按 <see cref="ISearchProvider.Priority"/> 升序追加。</param>
    /// <param name="telemetryService">可选遥测服务，记录调度指标。</param>
    /// <param name="logger">可选日志记录器。</param>
    public SearchProviderCoordinator(
        IEnumerable<ISearchProvider> providers,
        ITelemetryService? telemetryService = null,
        ILogger<SearchProviderCoordinator>? logger = null)
        : this(providers, telemetryService, logger, SearchProviderChainData.Default) { }

    internal SearchProviderCoordinator(
        IEnumerable<ISearchProvider> providers,
        ITelemetryService? telemetryService,
        ILogger<SearchProviderCoordinator>? logger,
        SearchProviderChainData chainData) {
        ArgumentNullException.ThrowIfNull(chainData);
        _telemetryService = telemetryService;
        _logger = logger;
        _orderedProviders = OrderProviders(providers, chainData.SearchChain, out _unresolvedConfiguredProviders);
        if (!_unresolvedConfiguredProviders.IsEmpty) {
            _logger?.LogWarning("[SEARCH-CHAIN] 以下配置供应商当前未注册，已忽略: {Providers}",
                string.Join(", ", _unresolvedConfiguredProviders));
        }
    }

    /// <summary>当前配置中列出但未在 DI 中注册的供应商名（诊断用）。</summary>
    internal IReadOnlyList<string> UnresolvedConfiguredProviders => _unresolvedConfiguredProviders;

    /// <inheritdoc />
    public async Task<WebSearchResult> SearchAsync(SearchRequest request, CancellationToken cancellationToken = default) {
        var execution = await SearchWithTraceAsync(request, cancellationToken).ConfigureAwait(false);
        return execution.Result;
    }

    internal async Task<SearchExecutionResult> SearchWithTraceAsync(SearchRequest request, CancellationToken cancellationToken = default) {
        var stopwatch = Stopwatch.StartNew();
        var failedProviders = new List<(string Name, string Error)>();
        var attempts = new List<SearchAttemptTrace>(_orderedProviders.Length);
        var availableCount = 0;

        foreach (var provider in _orderedProviders) {
            if (!provider.IsAvailable) {
                _logger?.LogDebug("搜索供应商 {Name} 不可用，跳过", provider.Name);
                attempts.Add(new SearchAttemptTrace(provider.Name, "unavailable", "IsAvailable=false"));
                continue;
            }
            availableCount++;

            var invocation = await InvokeProviderAsync(provider, request, cancellationToken).ConfigureAwait(false);
            if (invocation.Result is { Success: true } success) {
                stopwatch.Stop();
                attempts.Add(new SearchAttemptTrace(provider.Name, "success"));
                _logger?.LogInformation("搜索成功，供应商 {Name}，结果数 {Count}，轨迹 {Trace}",
                    provider.Name, success.Results.Count, FormatTrace(attempts));
                RecordSearchMetrics(true, provider.Name, success.Results.Count);
                return new SearchExecutionResult(
                    new WebSearchResult(true, request.Query, success.Results, success.Results.Count,
                        DurationSeconds: stopwatch.Elapsed.TotalSeconds),
                    attempts);
            }

            var error = invocation.ErrorMessage ?? invocation.Result?.ErrorMessage ?? "Unknown error";
            failedProviders.Add((provider.Name, error));
            attempts.Add(new SearchAttemptTrace(provider.Name, invocation.Threw ? "exception" : "failed", error));
            _logger?.LogWarning("搜索供应商 {Name} {Outcome}: {Error}",
                provider.Name, invocation.Threw ? "抛出异常" : "失败", error);
            RecordSearchMetrics(false, provider.Name, 0);
        }

        stopwatch.Stop();
        var aggregateError = availableCount == 0
            ? "No search provider is available. Configure at least one provider (DEEPSEEK_API_KEY/TAVILY_API_KEY/SERPER_API_KEY/BRAVE_API_KEY/SEARXNG_URL) or ensure SubAgent fallback is registered."
            : "All search providers failed: " + string.Join("; ", failedProviders.Select(p => $"{p.Name}({p.Error})"));
        _logger?.LogError("所有搜索供应商失败。可用 {Available}，失败 {Failed}，轨迹 {Trace}",
            availableCount, failedProviders.Count, FormatTrace(attempts));
        return new SearchExecutionResult(
            new WebSearchResult(false, request.Query, [], 0,
                DurationSeconds: stopwatch.Elapsed.TotalSeconds,
                ErrorMessage: aggregateError),
            attempts);
    }

    private async Task<ProviderInvocation> InvokeProviderAsync(ISearchProvider provider, SearchRequest request, CancellationToken cancellationToken) {
        try {
            _logger?.LogDebug("尝试搜索供应商 {Name} (Priority={Priority})", provider.Name, provider.Priority);
            var result = await provider.SearchAsync(request, cancellationToken).ConfigureAwait(false);
            return new ProviderInvocation(result, null, false);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogError(ex, "搜索供应商 {Name} 抛出异常", provider.Name);
            return new ProviderInvocation(null, ex.Message, true);
        }
    }

    private static string FormatTrace(List<SearchAttemptTrace> attempts)
        => attempts.Count == 0 ? "(empty)" : string.Join(" > ", attempts.Select(a => $"{a.Provider}:{a.Outcome}"));

    private static ImmutableArray<ISearchProvider> OrderProviders(
        IEnumerable<ISearchProvider> providers,
        IReadOnlyList<string> chain,
        out ImmutableArray<string> unresolved) {
        var list = providers.ToList();
        var duplicate = list.GroupBy(p => p.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) {
            throw new InvalidOperationException($"[SEARCH-CHAIN] 注册了重复的搜索供应商名 '{duplicate.Key}'");
        }

        var byName = list.ToDictionary(p => p.Name, StringComparer.Ordinal);
        var ordered = new List<ISearchProvider>(list.Count);
        foreach (var name in chain) {
            if (byName.Remove(name, out var matched)) {
                ordered.Add(matched);
            }
        }
        ordered.AddRange(byName.Values.OrderBy(p => p.Priority).ThenBy(p => p.Name, StringComparer.Ordinal));
        unresolved = chain.Where(name => !list.Any(p => string.Equals(p.Name, name, StringComparison.Ordinal)))
            .ToImmutableArray();
        return ordered.ToImmutableArray();
    }

    private void RecordSearchMetrics(bool isSuccess, string providerName, int resultCount)
        => ToolTelemetryHelper.RecordToolCount(_telemetryService, "web.search.provider.count", providerName, isSuccess, "Web search provider invocation count");

    private sealed record ProviderInvocation(SearchProviderResult? Result, string? ErrorMessage, bool Threw);
}

/// <summary>
/// 搜索供应商调度器接口 — <see cref="WebService"/> 通过此接口委托多供应商搜索。
/// </summary>
public interface ISearchProviderCoordinator {
    /// <summary>
    /// 异步执行多供应商搜索，按配置顺序遍历可用供应商，返回第一个成功结果或聚合错误。
    /// </summary>
    /// <param name="request">统一搜索请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>搜索结果。</returns>
    Task<WebSearchResult> SearchAsync(SearchRequest request, CancellationToken cancellationToken = default);
}