namespace Core.Context.Compression;

/// <summary>
/// 压缩策略评分配置 — 严格加载 <c>compression_strategy.yml</c>：默认注册顺序与评分链、权重。
/// </summary>
internal sealed class CompressionStrategyData {
    internal const string ResourceName = "JoinCode.Brain.ContextCompression.compression_strategy.yml";

    private static readonly Lazy<CompressionStrategyData> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly FrozenSet<string> BuiltInStrategies = new[] {
        "CodeContentCompressor", "DialogueCompressor", "ReferenceIndexCompressor",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> KnownScorers = new[] { "priority", "ratio" }.ToFrozenSet(StringComparer.Ordinal);

    private CompressionStrategyData(double priorityWeight, double ratioWeight, IReadOnlyList<string> strategyOrder, IReadOnlyList<string> scoringChain) {
        PriorityWeight = priorityWeight;
        RatioWeight = ratioWeight;
        StrategyOrder = strategyOrder;
        ScoringChain = scoringChain;
    }

    internal static CompressionStrategyData Default => Shared.Value;
    internal double PriorityWeight { get; }
    internal double RatioWeight { get; }
    internal IReadOnlyList<string> StrategyOrder { get; }
    internal IReadOnlyList<string> ScoringChain { get; }

    private static CompressionStrategyData Load() {
        var assembly = typeof(CompressionStrategyData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[COMPRESSION-STRATEGY-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static CompressionStrategyData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        if (SimpleYaml.RequireScalar(root, "schema_version", source) != "1") {
            throw SimpleYaml.Fail(source, root, "schema_version 必须为 1");
        }

        var priorityWeight = ParseNonNegative(root, "priority_weight", source);
        var ratioWeight = ParseNonNegative(root, "ratio_weight", source);
        var order = ParseOrder(root, source);
        var chain = ParseChain(root, source);
        return new CompressionStrategyData(priorityWeight, ratioWeight, order, chain);
    }

    private static double ParseNonNegative(YamlMappingNode root, string key, string source) {
        var raw = SimpleYaml.RequireScalar(root, key, source);
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < 0 || double.IsNaN(value) || double.IsInfinity(value)) {
            throw SimpleYaml.Fail(source, root, $"字段 '{key}' 必须是非负数，实际为 '{raw}'");
        }
        return value;
    }

    private static IReadOnlyList<string> ParseOrder(YamlMappingNode root, string source) {
        var order = SimpleYaml.GetScalarList(root, "strategy_order", source);
        if (order.Count == 0) throw SimpleYaml.Fail(source, root, "strategy_order 不能为空");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in order) {
            if (string.IsNullOrWhiteSpace(name)) throw SimpleYaml.Fail(source, root, "strategy_order 含空白策略名");
            if (!BuiltInStrategies.Contains(name)) throw SimpleYaml.Fail(source, root, $"strategy_order 含未知内置策略 '{name}'");
            if (!seen.Add(name)) throw SimpleYaml.Fail(source, root, $"strategy_order 策略重复 '{name}'");
        }
        return order.ToList();
    }

    private static IReadOnlyList<string> ParseChain(YamlMappingNode root, string source) {
        var chain = SimpleYaml.GetScalarList(root, "scoring_chain", source);
        if (chain.Count != KnownScorers.Count) throw SimpleYaml.Fail(source, root, "scoring_chain 必须恰好包含 priority 与 ratio 各一次");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stage in chain) {
            if (!KnownScorers.Contains(stage)) throw SimpleYaml.Fail(source, root, $"scoring_chain 含未知评分层 '{stage}'");
            if (!seen.Add(stage)) throw SimpleYaml.Fail(source, root, $"scoring_chain 评分层重复 '{stage}'");
        }
        return chain.ToList();
    }
}