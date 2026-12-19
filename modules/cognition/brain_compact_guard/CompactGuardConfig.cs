namespace Core.Context.Compact.Guard;

/// <summary>压缩输出守卫配置 — 严格解析 compact_guard.yml，关键词与规则顺序单一数据源。</summary>
internal sealed class CompactGuardConfig {
    internal const string ResourceName = "JoinCode.Brain.CompactGuard.compact_guard.yml";

    private static readonly string[] ExpectedRuleIds = [
        "non-empty", "gibberish", "collapse", "repetition", "intervention-keyword", "format", "default-valid",
    ];

    private static readonly Lazy<CompactGuardConfig> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private CompactGuardConfig(IReadOnlyList<string> rules, IReadOnlyList<string> intervention, IReadOnlyList<string> selfReference, IReadOnlyList<string> truncation) {
        Rules = rules;
        InterventionKeywords = intervention;
        SelfReferenceKeywords = selfReference;
        TruncationMarkers = truncation;
    }

    internal static CompactGuardConfig Default => SharedLazy.Value;

    internal IReadOnlyList<string> Rules { get; }
    internal IReadOnlyList<string> InterventionKeywords { get; }
    internal IReadOnlyList<string> SelfReferenceKeywords { get; }
    internal IReadOnlyList<string> TruncationMarkers { get; }

    private static CompactGuardConfig Load() {
        var assembly = typeof(CompactGuardConfig).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static CompactGuardConfig Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        foreach (var key in root.Children.Keys) {
            if (key is not YamlScalarNode { Value: "version" or "rules" or "intervention_keywords" or "self_reference_keywords" or "truncation_markers" }) {
                throw SimpleYaml.Fail(source, root, $"未知顶层字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
        if (SimpleYaml.RequireScalar(root, "version", source) != "1") throw SimpleYaml.Fail(source, root, "version 必须为 1");
        var seq = SimpleYaml.TryGetSequence(root, "rules", source) ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'rules'");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var rules = new List<string>();
        foreach (var item in seq) {
            if (item is not YamlMappingNode map) throw SimpleYaml.Fail(source, item, "rules 条目必须是映射节点");
            foreach (var key in map.Children.Keys) {
                if (key is not YamlScalarNode { Value: "id" or "enabled" }) {
                    throw SimpleYaml.Fail(source, map, $"未知字段 '{(key as YamlScalarNode)?.Value}'");
                }
            }
            var id = SimpleYaml.RequireScalar(map, "id", source);
            if (!ExpectedRuleIds.Contains(id, StringComparer.Ordinal)) throw SimpleYaml.Fail(source, map, $"未知规则 id '{id}'");
            if (!seen.Add(id)) throw SimpleYaml.Fail(source, map, $"规则 id '{id}' 重复");
            var enabled = SimpleYaml.RequireScalar(map, "enabled", source) switch {
                "true" => true,
                "false" => false,
                _ => throw SimpleYaml.Fail(source, map, $"规则 '{id}' enabled 必须为 true/false"),
            };
            if (enabled) rules.Add(id);
        }
        foreach (var expected in ExpectedRuleIds) {
            if (!seen.Contains(expected)) throw SimpleYaml.Fail(source, seq, $"YAML 缺少规则 '{expected}'");
        }
        if (rules.Count == 0) throw SimpleYaml.Fail(source, seq, "rules 不允许全部禁用");
        return new CompactGuardConfig(
            rules,
            SimpleYaml.GetScalarList(root, "intervention_keywords", source),
            SimpleYaml.GetScalarList(root, "self_reference_keywords", source),
            SimpleYaml.GetScalarList(root, "truncation_markers", source));
    }
}