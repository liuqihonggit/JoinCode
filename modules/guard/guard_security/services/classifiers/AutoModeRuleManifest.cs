namespace Core.Security.Services;

/// <summary>Auto 模式分类规则声明 — 顺序与启用状态来自 <c>resources/guard/auto_mode_rules.yml</c>。</summary>
internal sealed class AutoModeRuleManifest {
    internal const string ResourceName = "JoinCode.Guard.auto_mode_rules.yml";

    private static readonly string[] ExpectedIds = [
        "read-only", "delete-preview", "dangerous-command", "sensitive-tool",
        "sensitive-path", "safe-write", "default-medium",
    ];

    private static readonly Lazy<string[]> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private AutoModeRuleManifest(string[] rules) => Rules = rules;

    internal static AutoModeRuleManifest Default => new(SharedLazy.Value);

    internal IReadOnlyList<string> Rules { get; }

    private static string[] Load() {
        var assembly = typeof(AutoModeRuleManifest).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static string[] Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        foreach (var key in root.Children.Keys) {
            if (key is not YamlScalarNode { Value: "version" or "rules" }) {
                throw SimpleYaml.Fail(source, root, $"未知顶层字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
        if (SimpleYaml.RequireScalar(root, "version", source) != "1") throw SimpleYaml.Fail(source, root, "version 必须为 1");
        var seq = SimpleYaml.TryGetSequence(root, "rules", source) ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'rules'");
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var seenOrders = new HashSet<int>();
        var items = new List<(string Id, int Order, bool Enabled)>();
        foreach (var item in seq) {
            if (item is not YamlMappingNode map) throw SimpleYaml.Fail(source, item, "rules 条目必须是映射节点");
            foreach (var key in map.Children.Keys) {
                if (key is not YamlScalarNode { Value: "id" or "order" or "enabled" }) {
                    throw SimpleYaml.Fail(source, map, $"未知字段 '{(key as YamlScalarNode)?.Value}'");
                }
            }
            var id = SimpleYaml.RequireScalar(map, "id", source);
            if (!ExpectedIds.Contains(id, StringComparer.Ordinal)) throw SimpleYaml.Fail(source, map, $"未知规则 id '{id}'");
            if (!seenIds.Add(id)) throw SimpleYaml.Fail(source, map, $"规则 id '{id}' 重复");
            var order = SimpleYaml.TryGetInt(map, "order", source) ?? throw SimpleYaml.Fail(source, map, $"规则 '{id}' 缺少 order");
            if (order <= 0) throw SimpleYaml.Fail(source, map, $"规则 '{id}' order 必须为正整数");
            if (!seenOrders.Add(order)) throw SimpleYaml.Fail(source, map, $"规则 order {order} 重复");
            var enabledText = SimpleYaml.RequireScalar(map, "enabled", source);
            var enabled = enabledText switch {
                "true" => true,
                "false" => false,
                _ => throw SimpleYaml.Fail(source, map, $"规则 '{id}' enabled 必须为 true/false"),
            };
            items.Add((id, order, enabled));
        }
        foreach (var expected in ExpectedIds) {
            if (!seenIds.Contains(expected)) throw SimpleYaml.Fail(source, seq, $"YAML 缺少规则 '{expected}'");
        }
        return [.. items.Where(i => i.Enabled).OrderBy(i => i.Order).Select(i => i.Id)];
    }
}