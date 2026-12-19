namespace McpToolDispatch;

/// <summary>工具健康状态机策略 — 严格加载 tool_health_policy.yml，阈值与状态集合单一数据源。</summary>
internal sealed class ToolHealthPolicy {
    internal const string ResourceName = "JoinCode.Mcp.ToolDispatch.tool_health_policy.yml";

    private static readonly Lazy<ToolHealthPolicy> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private ToolHealthPolicy(int warningFailures, int degradedFailures, int circuitOpenFailures, int warningScoreMax, int degradedScoreMax) {
        WarningConsecutiveFailures = warningFailures;
        DegradedConsecutiveFailures = degradedFailures;
        CircuitOpenConsecutiveFailures = circuitOpenFailures;
        WarningScoreMax = warningScoreMax;
        DegradedScoreMax = degradedScoreMax;
    }

    internal static ToolHealthPolicy Default => SharedLazy.Value;

    internal int WarningConsecutiveFailures { get; }
    internal int DegradedConsecutiveFailures { get; }
    internal int CircuitOpenConsecutiveFailures { get; }
    internal int WarningScoreMax { get; }
    internal int DegradedScoreMax { get; }

    private static ToolHealthPolicy Load() {
        var assembly = typeof(ToolHealthPolicy).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static ToolHealthPolicy Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        foreach (var key in root.Children.Keys) {
            if (key is not YamlScalarNode { Value: "schema_version" or "thresholds" or "states" or "events" }) {
                throw SimpleYaml.Fail(source, root, $"未知顶层字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
        if (SimpleYaml.RequireScalar(root, "schema_version", source) != "1") throw SimpleYaml.Fail(source, root, "schema_version 必须为 1");
        var thresholds = SimpleYaml.TryGetMapping(root, "thresholds", source) ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'thresholds'");
        foreach (var key in thresholds.Children.Keys) {
            if (key is not YamlScalarNode { Value: "warning_consecutive_failures" or "degraded_consecutive_failures" or "circuit_open_consecutive_failures" or "warning_score_max" or "degraded_score_max" }) {
                throw SimpleYaml.Fail(source, thresholds, $"未知阈值字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
        var warning = RequireInt(thresholds, "warning_consecutive_failures", source);
        var degraded = RequireInt(thresholds, "degraded_consecutive_failures", source);
        var open = RequireInt(thresholds, "circuit_open_consecutive_failures", source);
        if (warning <= 0 || degraded < warning || open < degraded) throw SimpleYaml.Fail(source, thresholds, "阈值必须满足 0 < warning <= degraded <= circuit_open");
        var states = SimpleYaml.GetScalarList(root, "states", source);
        if (!states.SequenceEqual(["Healthy", "Warning", "Degraded", "CircuitOpen"], StringComparer.Ordinal)) throw SimpleYaml.Fail(source, root, "states 必须覆盖 Healthy/Warning/Degraded/CircuitOpen");
        var events = SimpleYaml.GetScalarList(root, "events", source);
        if (!events.SequenceEqual(["Success", "Failure", "Reset", "Decay", "Boost", "BoostExpired"], StringComparer.Ordinal)) throw SimpleYaml.Fail(source, root, "events 必须覆盖全部健康状态机事件");
        return new ToolHealthPolicy(warning, degraded, open,
            RequireInt(thresholds, "warning_score_max", source), RequireInt(thresholds, "degraded_score_max", source));
    }

    private static int RequireInt(YamlMappingNode map, string key, string source) {
        return SimpleYaml.TryGetInt(map, key, source) ?? throw SimpleYaml.Fail(source, map, $"缺少阈值 '{key}'");
    }

    internal ToolHealthState DeriveState(ToolHealthRecord record) {
        if (!record.IsEnabled) return ToolHealthState.CircuitOpen;
        if (record.ConsecutiveFailures >= CircuitOpenConsecutiveFailures) return ToolHealthState.CircuitOpen;
        if (record.ConsecutiveFailures >= DegradedConsecutiveFailures || record.Score <= DegradedScoreMax) return ToolHealthState.Degraded;
        if (record.ConsecutiveFailures >= WarningConsecutiveFailures || record.Score <= WarningScoreMax) return ToolHealthState.Warning;
        return ToolHealthState.Healthy;
    }
}