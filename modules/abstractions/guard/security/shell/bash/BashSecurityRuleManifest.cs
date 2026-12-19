namespace JoinCode.Abstractions.Security.Shell;

/// <summary>单条 Bash 安全规则声明 — 来自 <c>resources/guard/bash_security_rules.yml</c>。</summary>
public sealed record BashSecurityRuleSpec(
    string Id,
    BashSecurityCheckId CheckId,
    int Order,
    string? NodeType,
    string Message,
    bool Enabled);

/// <summary>
/// Bash 安全规则统一清单 — 严格解析 YAML 并校验层内唯一 id/order；失败直接抛错（fail-closed）。
/// </summary>
public static class BashSecurityRuleManifest {
    /// <summary>内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.Guard.bash_security_rules.yml";

    private static readonly Lazy<BashSecurityRuleManifestData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>默认清单。</summary>
    public static BashSecurityRuleManifestData Default => SharedLazy.Value;

    private static BashSecurityRuleManifestData Load() {
        var assembly = typeof(BashSecurityRuleManifest).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    /// <summary>解析并严格校验 YAML。</summary>
    public static BashSecurityRuleManifestData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        foreach (var key in root.Children.Keys) {
            if (key is not YamlScalarNode { Value: "version" or "layers" }) {
                throw SimpleYaml.Fail(source, root, $"未知顶层字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
        if (SimpleYaml.RequireScalar(root, "version", source) != "1") throw SimpleYaml.Fail(source, root, "version 必须为 1");
        var layers = SimpleYaml.TryGetMapping(root, "layers", source) ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'layers'");
        foreach (var key in layers.Children.Keys) {
            if (key is not YamlScalarNode { Value: "precheck" or "regex" }) {
                throw SimpleYaml.Fail(source, layers, $"未知层 '{(key as YamlScalarNode)?.Value}'");
            }
        }
        var precheck = ParseLayer(layers, "precheck", source, true);
        var regex = ParseLayer(layers, "regex", source, false);
        return new BashSecurityRuleManifestData(precheck, regex);
    }

    private static IReadOnlyList<BashSecurityRuleSpec> ParseLayer(YamlMappingNode layers, string layerName, string source, bool requireNodeType) {
        var seq = SimpleYaml.TryGetSequence(layers, layerName, source)
            ?? throw SimpleYaml.Fail(source, layers, $"缺少必填层 '{layerName}'");
        var result = new List<BashSecurityRuleSpec>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var orders = new HashSet<int>();
        foreach (var item in seq) {
            if (item is not YamlMappingNode map) throw SimpleYaml.Fail(source, item, "规则条目必须是映射节点");
            foreach (var key in map.Children.Keys) {
                if (key is not YamlScalarNode { Value: "id" or "check_id" or "order" or "node_type" or "message" or "enabled" }) {
                    throw SimpleYaml.Fail(source, map, $"未知字段 '{(key as YamlScalarNode)?.Value}'");
                }
            }
            var id = SimpleYaml.RequireScalar(map, "id", source);
            var checkIdText = SimpleYaml.RequireScalar(map, "check_id", source);
            if (!Enum.TryParse<BashSecurityCheckId>(checkIdText, ignoreCase: false, out var checkId)) {
                throw SimpleYaml.Fail(source, map, $"未知 check_id '{checkIdText}'");
            }
            var order = SimpleYaml.TryGetInt(map, "order", source) ?? throw SimpleYaml.Fail(source, map, $"规则 '{id}' 缺少 order");
            if (order <= 0) throw SimpleYaml.Fail(source, map, $"规则 '{id}' order 必须为正整数");
            var message = SimpleYaml.RequireScalar(map, "message", source);
            var enabled = ParseBool(map, "enabled", id, source);
            var nodeType = SimpleYaml.TryGetScalar(map, "node_type");
            if (requireNodeType && string.IsNullOrWhiteSpace(nodeType)) throw SimpleYaml.Fail(source, map, $"预检规则 '{id}' 缺少 node_type");
            if (!requireNodeType && nodeType is not null) throw SimpleYaml.Fail(source, map, $"正则规则 '{id}' 不应声明 node_type");
            if (!ids.Add(id)) throw SimpleYaml.Fail(source, map, $"层 '{layerName}' 规则 id '{id}' 重复");
            if (!orders.Add(order)) throw SimpleYaml.Fail(source, map, $"层 '{layerName}' order {order} 重复");
            result.Add(new BashSecurityRuleSpec(id, checkId, order, nodeType, message, enabled));
        }
        return [.. result.OrderBy(r => r.Order)];
    }

    private static bool ParseBool(YamlMappingNode map, string key, string id, string source) {
        var value = SimpleYaml.RequireScalar(map, key, source);
        return value switch {
            "true" => true,
            "false" => false,
            _ => throw SimpleYaml.Fail(source, map, $"规则 '{id}' 的 {key} 必须为 true/false"),
        };
    }
}

/// <summary>Bash 安全规则清单数据 — 预检层与正则层各自独立顺序。</summary>
public sealed class BashSecurityRuleManifestData {
    /// <summary>创建清单数据。</summary>
    public BashSecurityRuleManifestData(IReadOnlyList<BashSecurityRuleSpec> precheck, IReadOnlyList<BashSecurityRuleSpec> regex) {
        Precheck = precheck;
        Regex = regex;
    }

    /// <summary>预检层规则（按 order 升序）。</summary>
    public IReadOnlyList<BashSecurityRuleSpec> Precheck { get; }

    /// <summary>正则层规则（按 order 升序）。</summary>
    public IReadOnlyList<BashSecurityRuleSpec> Regex { get; }
}