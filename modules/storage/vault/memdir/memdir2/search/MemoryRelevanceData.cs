namespace Core.Memdir;

/// <summary>记忆相关性评分权重（来自 <c>memory_relevance.yml</c>）。</summary>
internal readonly record struct MemoryRelevanceWeights(
    double Keyword,
    double Tag,
    double Title,
    double TypeWeight,
    double AgingCurrent,
    double AgingCalculated,
    double AccessFrequency,
    double LogBase,
    double MaxScore);

/// <summary>
/// 记忆相关性配置 — 严格加载 <c>memory_relevance.yml</c>：
/// 分词最小长度、默认返回数、分数上限、评分层顺序与权重。
/// </summary>
internal sealed class MemoryRelevanceData {
    internal const string ResourceName = "JoinCode.Vault.memory_relevance.yml";

    private static readonly Lazy<MemoryRelevanceData> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly FrozenSet<string> KnownLayers = new[] {
        "keyword", "tags", "title", "type-weight", "aging-blend", "access-frequency",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly string[] WeightKeys = [
        "keyword", "tag", "title", "type_weight", "aging_current", "aging_calculated", "access_frequency", "log_base",
    ];

    private MemoryRelevanceData(
        int minWordLength,
        int defaultMaxResults,
        double maxScore,
        IReadOnlyList<string> scoringChain,
        MemoryRelevanceWeights weights) {
        MinWordLength = minWordLength;
        DefaultMaxResults = defaultMaxResults;
        MaxScore = maxScore;
        ScoringChain = scoringChain;
        Weights = weights;
    }

    internal static MemoryRelevanceData Default => Shared.Value;

    internal int MinWordLength { get; }
    internal int DefaultMaxResults { get; }
    internal double MaxScore { get; }
    internal IReadOnlyList<string> ScoringChain { get; }
    internal MemoryRelevanceWeights Weights { get; }

    private static MemoryRelevanceData Load() {
        var assembly = typeof(MemoryRelevanceData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[MEMORY-RELEVANCE-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static MemoryRelevanceData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, ["schema_version", "min_word_length", "default_max_results", "max_score", "scoring_chain", "weights"], source, "顶层");
        if (SimpleYaml.RequireScalar(root, "schema_version", source) != "1") {
            throw SimpleYaml.Fail(source, root, "schema_version 必须为 1");
        }
        var chain = ParseChain(root, source);
        var minWordLength = RequirePositiveInt(root, "min_word_length", source);
        var defaultMax = RequirePositiveInt(root, "default_max_results", source);
        var weights = ParseWeights(root, source);
        if (weights.MaxScore <= 0 || weights.MaxScore > 1.0) {
            throw SimpleYaml.Fail(source, root, "max_score 必须在 (0, 1] 内");
        }
        if (weights.LogBase <= 1.0) {
            throw SimpleYaml.Fail(source, root, "weights.log_base 必须大于 1");
        }
        return new MemoryRelevanceData(minWordLength, defaultMax, weights.MaxScore, chain, weights);
    }

    private static IReadOnlyList<string> ParseChain(YamlMappingNode root, string source) {
        var chain = SimpleYaml.GetScalarList(root, "scoring_chain", source);
        if (chain.Count != KnownLayers.Count
            || chain.Distinct(StringComparer.Ordinal).Count() != chain.Count
            || chain.Any(id => !KnownLayers.Contains(id))) {
            throw SimpleYaml.Fail(source, root,
                "scoring_chain 必须恰好包含 keyword/tags/title/type-weight/aging-blend/access-frequency 各一次");
        }
        return chain;
    }

    private static MemoryRelevanceWeights ParseWeights(YamlMappingNode root, string source) {
        var maxScore = RequireDouble(root, "max_score", source);
        var weightsMap = SimpleYaml.TryGetMapping(root, "weights", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'weights'");
        EnsureOnlyKeys(weightsMap, WeightKeys, source, "weights");
        foreach (var key in WeightKeys) {
            var value = RequireDouble(weightsMap, key, source);
            if (value < 0) {
                throw SimpleYaml.Fail(source, weightsMap, $"weights.{key} 不能为负数");
            }
        }
        return new MemoryRelevanceWeights(
            RequireDouble(weightsMap, "keyword", source),
            RequireDouble(weightsMap, "tag", source),
            RequireDouble(weightsMap, "title", source),
            RequireDouble(weightsMap, "type_weight", source),
            RequireDouble(weightsMap, "aging_current", source),
            RequireDouble(weightsMap, "aging_calculated", source),
            RequireDouble(weightsMap, "access_frequency", source),
            RequireDouble(weightsMap, "log_base", source),
            maxScore);
    }

    private static double RequireDouble(YamlMappingNode map, string key, string source) {
        var raw = SimpleYaml.RequireScalar(map, key, source);
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value)) {
            throw SimpleYaml.Fail(source, map, $"字段 '{key}' 必须是有限数字，实际为 '{raw}'");
        }
        return value;
    }

    private static int RequirePositiveInt(YamlMappingNode root, string key, string source) {
        var value = SimpleYaml.TryGetInt(root, key, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'");
        if (value <= 0) {
            throw SimpleYaml.Fail(source, root, $"字段 '{key}' 必须大于 0");
        }
        return value;
    }

    private static void EnsureOnlyKeys(YamlMappingNode map, IEnumerable<string> allowed, string source, string scope) {
        foreach (var key in map.Children.Keys) {
            if (key is not YamlScalarNode scalar || scalar.Value is null || !allowed.Contains(scalar.Value, StringComparer.Ordinal)) {
                throw SimpleYaml.Fail(source, map, $"{scope} 包含未知字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
    }
}