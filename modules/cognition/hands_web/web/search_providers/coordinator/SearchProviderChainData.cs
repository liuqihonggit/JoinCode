namespace Services.Web;

/// <summary>
/// 搜索供应商链配置 — 严格加载 <c>search_providers.yml</c>：
/// 声明 provider 名称的优先调用顺序；未列出的已注册 provider 按原 Priority 追加尾。
/// </summary>
internal sealed class SearchProviderChainData {
    internal const string ResourceName = "JoinCode.Hands.Web.search_providers.yml";

    private static readonly Lazy<SearchProviderChainData> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private SearchProviderChainData(IReadOnlyList<string> searchChain) {
        SearchChain = searchChain;
    }

    internal static SearchProviderChainData Default => Shared.Value;

    internal IReadOnlyList<string> SearchChain { get; }

    private static SearchProviderChainData Load() {
        var assembly = typeof(SearchProviderChainData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[SEARCH-CHAIN-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static SearchProviderChainData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, ["schema_version", "chains"], source, "顶层");
        if (SimpleYaml.RequireScalar(root, "schema_version", source) != "1") {
            throw SimpleYaml.Fail(source, root, "schema_version 必须为 1");
        }
        var chains = SimpleYaml.TryGetMapping(root, "chains", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'chains'");
        EnsureOnlyKeys(chains, ["search"], source, "chains");
        var chain = SimpleYaml.GetScalarList(chains, "search", source);
        if (chain.Count == 0) {
            throw SimpleYaml.Fail(source, chains, "chains.search 不能为空");
        }
        if (chain.Any(string.IsNullOrWhiteSpace) || chain.Distinct(StringComparer.Ordinal).Count() != chain.Count) {
            throw SimpleYaml.Fail(source, chains, "chains.search 不能包含空白或重复供应商名");
        }
        return new SearchProviderChainData(chain);
    }

    private static void EnsureOnlyKeys(YamlMappingNode map, IEnumerable<string> allowed, string source, string scope) {
        foreach (var key in map.Children.Keys) {
            if (key is not YamlScalarNode scalar || scalar.Value is null || !allowed.Contains(scalar.Value, StringComparer.Ordinal)) {
                throw SimpleYaml.Fail(source, map, $"{scope} 包含未知字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
    }
}