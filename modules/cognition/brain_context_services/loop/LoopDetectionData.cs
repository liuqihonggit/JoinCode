namespace Core.Context;

/// <summary>
/// 循环检测配置数据 — 严格加载 <c>loop_detection.yml</c>，提供具名检测层链顺序与参数指纹键表。
/// </summary>
internal sealed class LoopDetectionData {
    internal const string ResourceName = "JoinCode.Brain.ContextServices.loop_detection.yml";

    private static readonly Lazy<LoopDetectionData> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly FrozenSet<string> TextLayerIds = new[] {
        "output-loop",
        "logic-fingerprint",
        "shannon-entropy",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> DetectLayerIds = new[] {
        "output-loop",
        "logic-fingerprint",
    }.ToFrozenSet(StringComparer.Ordinal);

    private LoopDetectionData(
        IReadOnlyList<string> detectChain,
        IReadOnlyList<string> textLoopChain,
        IReadOnlyList<string> toolCallChain,
        IReadOnlyList<string> argsKeyOrder,
        int argsFallbackCount,
        int argsValueMaxLength) {
        DetectChain = detectChain;
        TextLoopChain = textLoopChain;
        ToolCallChain = toolCallChain;
        ArgsKeyOrder = argsKeyOrder;
        ArgsFallbackCount = argsFallbackCount;
        ArgsValueMaxLength = argsValueMaxLength;
    }

    internal static LoopDetectionData Default => Shared.Value;

    internal IReadOnlyList<string> DetectChain { get; }
    internal IReadOnlyList<string> TextLoopChain { get; }
    internal IReadOnlyList<string> ToolCallChain { get; }
    internal IReadOnlyList<string> ArgsKeyOrder { get; }
    internal int ArgsFallbackCount { get; }
    internal int ArgsValueMaxLength { get; }

    private static LoopDetectionData Load() {
        var assembly = typeof(LoopDetectionData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static LoopDetectionData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, ["schema_version", "chains", "args_fingerprint"], source, "顶层");
        if (SimpleYaml.RequireScalar(root, "schema_version", source) != "1") {
            throw SimpleYaml.Fail(source, root, "schema_version 必须为 1");
        }

        var chainsMap = SimpleYaml.TryGetMapping(root, "chains", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'chains'");
        EnsureOnlyKeys(chainsMap, ["detect", "text-loop", "tool-call"], source, "chains");

        var detect = RequireChain(chainsMap, "detect", source);
        var textLoop = RequireChain(chainsMap, "text-loop", source);
        var toolCall = RequireChain(chainsMap, "tool-call", source);
        ValidateChain(detect, "detect", DetectLayerIds, source, chainsMap);
        ValidateChain(textLoop, "text-loop", TextLayerIds, source, chainsMap);
        if (toolCall.Count != 1 || toolCall[0] != "tool-call-sequence") {
            throw SimpleYaml.Fail(source, chainsMap, "chains.tool-call 必须且只能包含 'tool-call-sequence'");
        }

        var argsMap = SimpleYaml.TryGetMapping(root, "args_fingerprint", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'args_fingerprint'");
        EnsureOnlyKeys(argsMap, ["keys", "fallback_keys", "value_max_length"], source, "args_fingerprint");
        var keys = SimpleYaml.GetScalarList(argsMap, "keys", source);
        if (keys.Count == 0) {
            throw SimpleYaml.Fail(source, argsMap, "args_fingerprint.keys 不能为空");
        }
        if (keys.Distinct(StringComparer.Ordinal).Count() != keys.Count) {
            throw SimpleYaml.Fail(source, argsMap, "args_fingerprint.keys 存在重复键");
        }
        var fallbackKeys = SimpleYaml.TryGetInt(argsMap, "fallback_keys", source)
            ?? throw SimpleYaml.Fail(source, argsMap, "缺少必填字段 'fallback_keys'");
        if (fallbackKeys < 0) {
            throw SimpleYaml.Fail(source, argsMap, "args_fingerprint.fallback_keys 不能为负数");
        }
        var maxLength = SimpleYaml.TryGetInt(argsMap, "value_max_length", source)
            ?? throw SimpleYaml.Fail(source, argsMap, "缺少必填字段 'value_max_length'");
        if (maxLength <= 0) {
            throw SimpleYaml.Fail(source, argsMap, "args_fingerprint.value_max_length 必须大于 0");
        }
        return new LoopDetectionData(detect, textLoop, toolCall, keys, fallbackKeys, maxLength);
    }

    private static IReadOnlyList<string> RequireChain(YamlMappingNode parent, string key, string source) {
        var chain = SimpleYaml.GetScalarList(parent, key, source);
        if (chain.Count == 0) {
            throw SimpleYaml.Fail(source, parent, $"chains.{key} 不能为空");
        }
        return chain;
    }

    private static void ValidateChain(
        IReadOnlyList<string> chain,
        string chainName,
        FrozenSet<string> allowedIds,
        string source,
        YamlMappingNode node) {
        if (chain.Distinct(StringComparer.Ordinal).Count() != chain.Count) {
            throw SimpleYaml.Fail(source, node, $"chains.{chainName} 存在重复层 id");
        }
        foreach (var id in chain) {
            if (!allowedIds.Contains(id)) {
                throw SimpleYaml.Fail(source, node, $"chains.{chainName} 包含未知或不允许的层 '{id}'");
            }
        }
    }

    private static void EnsureOnlyKeys(YamlMappingNode map, IReadOnlyList<string> allowedKeys, string source, string scope) {
        foreach (var key in map.Children.Keys) {
            if (key is not YamlScalarNode scalar || scalar.Value is null || !allowedKeys.Contains(scalar.Value, StringComparer.Ordinal)) {
                throw SimpleYaml.Fail(source, map, $"{scope} 包含未知字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
    }
}