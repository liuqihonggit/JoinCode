namespace Core.Query.Perception;

/// <summary>
/// 看门狗通知投递槽配置 — 严格加载内嵌 <c>watchdog_notice_sinks.yml</c>：
/// 内置投递槽的有序链（零件可裁剪）与优先级数值。
/// </summary>
internal sealed class WatchdogNoticeSinkData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Brain.Query.watchdog_notice_sinks.yml";

    private static readonly Lazy<WatchdogNoticeSinkData> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly FrozenSet<string> KnownSinks = new[] { "agent-waker", "mailbox" }.ToFrozenSet(StringComparer.Ordinal);

    private WatchdogNoticeSinkData(IReadOnlyList<string> chain, FrozenDictionary<string, int> priorities) {
        Chain = chain;
        Priorities = priorities;
    }

    /// <summary>内嵌默认配置。</summary>
    internal static WatchdogNoticeSinkData Default => Shared.Value;

    /// <summary>内置投递槽有序链。</summary>
    internal IReadOnlyList<string> Chain { get; }

    /// <summary>内置投递槽优先级。</summary>
    internal FrozenDictionary<string, int> Priorities { get; }

    /// <summary>读取指定内置投递槽优先级；配置裁剪掉该槽时返回兜底值（不影响按链顺序投递）。</summary>
    internal int PriorityOrDefault(string name, int fallback) =>
        Priorities.TryGetValue(name, out var value) ? value : fallback;

    private static WatchdogNoticeSinkData Load() {
        var assembly = typeof(WatchdogNoticeSinkData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[WATCHDOG-SINK-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识。</param>
    /// <returns>解析结果。</returns>
    internal static WatchdogNoticeSinkData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, ["schema_version", "notice_chain"], source, "顶层");
        if (SimpleYaml.RequireScalar(root, "schema_version", source) != "1") {
            throw SimpleYaml.Fail(source, root, "schema_version 必须为 1");
        }
        var sequence = SimpleYaml.TryGetSequence(root, "notice_chain", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'notice_chain'");
        if (sequence.Children.Count == 0) {
            throw SimpleYaml.Fail(source, sequence, "notice_chain 不能为空");
        }
        var chain = new List<string>(sequence.Children.Count);
        var priorities = new Dictionary<string, int>(StringComparer.Ordinal);
        var index = 0;
        foreach (var child in sequence.Children) {
            var map = child as YamlMappingNode
                ?? throw SimpleYaml.Fail(source, child, $"notice_chain[{index}] 必须为映射");
            EnsureOnlyKeys(map, ["name", "priority"], source, $"notice_chain[{index}]");
            var name = SimpleYaml.RequireScalar(map, "name", source);
            if (!KnownSinks.Contains(name)) {
                throw SimpleYaml.Fail(source, map, $"notice_chain[{index}] 含未知投递槽 '{name}'");
            }
            if (!priorities.TryAdd(name, 0)) {
                throw SimpleYaml.Fail(source, map, $"notice_chain 投递槽重复 '{name}'");
            }
            var priority = SimpleYaml.TryGetInt(map, "priority", source)
                ?? throw SimpleYaml.Fail(source, map, $"notice_chain[{index}] 缺少必填字段 'priority'");
            if (priority < 0) {
                throw SimpleYaml.Fail(source, map, $"notice_chain[{index}].priority 不能为负数");
            }
            priorities[name] = priority;
            chain.Add(name);
            index++;
        }
        return new WatchdogNoticeSinkData(chain, priorities.ToFrozenDictionary(StringComparer.Ordinal));
    }

    private static void EnsureOnlyKeys(YamlMappingNode map, IEnumerable<string> allowed, string source, string scope) {
        foreach (var key in map.Children.Keys) {
            if (key is not YamlScalarNode scalar || scalar.Value is null || !allowed.Contains(scalar.Value, StringComparer.Ordinal)) {
                throw SimpleYaml.Fail(source, map, $"{scope} 包含未知字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
    }
}