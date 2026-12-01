namespace Core.Query.DToT;

/// <summary>
/// 状态机/策略定义加载器 — 从程序集内嵌资源读取，支持 <c>JCC_DTOT_DIR</c> 同名文件覆盖。
/// <para>
/// 与提示词加载器同构：解析、校验全部在加载期完成且 fail-closed；
/// 纯内存入口 <see cref="ParseGraph"/>/<see cref="ParsePolicy"/> 便于无 IO 单测。
/// </para>
/// </summary>
internal static class DToTGraphLoader {
    /// <summary>状态机/策略内嵌资源前缀。</summary>
    public const string ResourcePrefix = "JoinCode.DToT.";

    private const string GraphFileName = "state_machine";
    private const string PolicyFileName = "policy";

    /// <summary>
    /// 按配置加载（<c>JCC_DTOT_DIR</c> 指向外部目录时同名整体覆盖）。
    /// </summary>
    /// <param name="fileSystem">文件系统抽象（外部目录覆盖时使用）。</param>
    /// <returns>已校验的图 + 策略。</returns>
    public static DToTGraphCatalog LoadConfigured(IFileSystem fileSystem) {
        ArgumentNullException.ThrowIfNull(fileSystem);
        var externalDir = Environment.GetEnvironmentVariable(JccEnvVar.DToTMutableStateDir.ToValue());
        var assembly = typeof(SimpleYaml).Assembly;
        if (string.IsNullOrWhiteSpace(externalDir)) {
            return new DToTGraphCatalog(
                ParseGraph(ReadEmbedded(assembly, GraphFileName), $"embedded:{ResourcePrefix}{GraphFileName}.yml"),
                ParsePolicy(ReadEmbedded(assembly, PolicyFileName), $"embedded:{ResourcePrefix}{PolicyFileName}.yml"));
        }

        if (!fileSystem.DirectoryExists(externalDir)) {
            throw new InvalidOperationException(
                $"[DTOT-DIR-NOT-FOUND] 外部 D-ToT 目录不存在: {externalDir}。" +
                $"处置: 修正 {JccEnvVar.DToTMutableStateDir.ToValue()}，或删除该环境变量。");
        }

        var graphPath = fileSystem.CombinePath(externalDir, GraphFileName + ".yml");
        var policyPath = fileSystem.CombinePath(externalDir, PolicyFileName + ".yml");
        return new DToTGraphCatalog(
            ParseGraph(ReadExternal(fileSystem, graphPath, assembly, GraphFileName), DescribeExternal(fileSystem, graphPath, GraphFileName)),
            ParsePolicy(ReadExternal(fileSystem, policyPath, assembly, PolicyFileName), DescribeExternal(fileSystem, policyPath, PolicyFileName)));
    }

    /// <summary>解析状态机图定义。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（错误定位用）。</param>
    /// <returns>已校验的图。</returns>
    public static DToTGraph ParseGraph(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var id = SimpleYaml.RequireScalar(root, "id", source);
        var version = SimpleYaml.TryGetInt(root, "version", source) ?? 1;
        var entry = SimpleYaml.RequireScalar(root, "entry", source);

        var budgetMap = SimpleYaml.TryGetMapping(root, "budget", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'budget'");
        var budget = new DToTBudget(
            SimpleYaml.TryGetInt(budgetMap, "total_ms", source) ?? 3000,
            SimpleYaml.TryGetInt(budgetMap, "max_llm_calls", source) ?? 1,
            SimpleYaml.TryGetInt(budgetMap, "max_turns_at_s3", source) ?? 2);

        var nodesSequence = SimpleYaml.TryGetSequence(root, "nodes", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'nodes'");
        if (nodesSequence.Children.Count == 0) {
            throw SimpleYaml.Fail(source, nodesSequence, "字段 'nodes' 不能为空");
        }

        var nodes = new Dictionary<string, DToTNode>(StringComparer.Ordinal);
        foreach (var child in nodesSequence.Children) {
            if (child is not YamlMappingNode nodeMap) {
                throw SimpleYaml.Fail(source, child, "字段 'nodes' 的元素必须是映射");
            }
            var node = ParseNode(nodeMap, source);
            if (!nodes.TryAdd(node.Id, node)) {
                throw SimpleYaml.Fail(source, nodeMap, $"节点 id 重复: '{node.Id}'");
            }
        }

        var graph = new DToTGraph(id, version, entry, budget, nodes.ToFrozenDictionary(StringComparer.Ordinal));
        DToTGraphValidator.Validate(graph, source);
        return graph;
    }

    /// <summary>解析 L2 换向门策略。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（错误定位用）。</param>
    /// <returns>策略。</returns>
    public static DToTPolicy ParsePolicy(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var version = SimpleYaml.TryGetInt(root, "version", source) ?? 1;
        var directionMap = SimpleYaml.TryGetMapping(root, "direction_change", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'direction_change'");

        var maxChanges = SimpleYaml.TryGetInt(directionMap, "max_changes", source) ?? 3;
        if (maxChanges < 1) {
            throw SimpleYaml.Fail(source, directionMap, $"字段 'max_changes' 必须 ≥ 1，实际为 {maxChanges}");
        }

        var requireRootCause = ParseBool(directionMap, "require_root_cause", source) ?? true;
        return new DToTPolicy(version, maxChanges, requireRootCause);
    }

    private static DToTNode ParseNode(YamlMappingNode nodeMap, string source) {
        var id = SimpleYaml.RequireScalar(nodeMap, "id", source);
        var kindRaw = SimpleYaml.RequireScalar(nodeMap, "kind", source);
        var kind = kindRaw switch {
            "deterministic" => DToTNodeKind.Deterministic,
            "llm_bounded" => DToTNodeKind.LlmBounded,
            "user_interaction" => DToTNodeKind.UserInteraction,
            _ => throw SimpleYaml.Fail(source, nodeMap, $"节点 '{id}' 的 kind 非法 '{kindRaw}'，合法值: deterministic / llm_bounded / user_interaction"),
        };

        var transitionsSequence = SimpleYaml.TryGetSequence(nodeMap, "transitions", source)
            ?? throw SimpleYaml.Fail(source, nodeMap, $"节点 '{id}' 缺少必填字段 'transitions'");

        var transitions = new List<DToTTransition>(transitionsSequence.Children.Count);
        foreach (var child in transitionsSequence.Children) {
            if (child is not YamlMappingNode transitionMap) {
                throw SimpleYaml.Fail(source, child, $"节点 '{id}' 的 transitions 元素必须是映射");
            }

            var whenMap = SimpleYaml.TryGetMapping(transitionMap, "when", source)
                ?? throw SimpleYaml.Fail(source, transitionMap, $"节点 '{id}' 的转移缺少 'when'");
            var fact = SimpleYaml.RequireScalar(whenMap, "fact", source);
            var opRaw = SimpleYaml.RequireScalar(whenMap, "op", source);
            if (!DToTPredicateEvaluator.TryParseOp(opRaw, out var op)) {
                throw SimpleYaml.Fail(source, whenMap, $"节点 '{id}' 的转移运算符非法 '{opRaw}'");
            }

            var value = ParseValue(TryGetChild(whenMap, "value"));
            var target = SimpleYaml.RequireScalar(transitionMap, "to", source);
            transitions.Add(new DToTTransition(new DToTPredicate(fact, op, value), target));
        }

        return new DToTNode(
            id,
            kind,
            SimpleYaml.GetScalarList(nodeMap, "tools", source),
            SimpleYaml.TryGetScalar(nodeMap, "tool_mode"),
            SimpleYaml.TryGetInt(nodeMap, "timeout_ms", source),
            SimpleYaml.TryGetScalar(nodeMap, "prompt"),
            SimpleYaml.TryGetInt(nodeMap, "max_tokens", source),
            SimpleYaml.GetScalarList(nodeMap, "inputs", source),
            SimpleYaml.GetScalarList(nodeMap, "outputs", source),
            transitions);
    }

    /// <summary>把 <c>when.value</c> 解析为联合值：序列 → 字符串数组，标量 → 布尔/整数/字符串。</summary>
    private static FactValue ParseValue(YamlNode? node) {
        switch (node) {
            case null:
                return FactValue.FromString(string.Empty);
            case YamlSequenceNode sequence:
                return FactValue.FromArray(sequence.Children
                    .OfType<YamlScalarNode>()
                    .Select(item => item.Value ?? string.Empty)
                    .ToArray());
            case YamlScalarNode scalar:
                var text = scalar.Value ?? string.Empty;
                if (bool.TryParse(text, out var flag)) return FactValue.FromBool(flag);
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)) return FactValue.FromInt(number);
                return FactValue.FromString(text);
            default:
                return FactValue.FromString(string.Empty);
        }
    }

    private static bool? ParseBool(YamlMappingNode map, string key, string source) {
        var raw = SimpleYaml.TryGetScalar(map, key);
        if (raw is null) return null;
        if (bool.TryParse(raw, out var value)) return value;
        throw SimpleYaml.Fail(source, map, $"字段 '{key}' 必须是布尔值，实际为 '{raw}'");
    }

    private static YamlNode? TryGetChild(YamlMappingNode map, string key) {
        foreach (var pair in map.Children) {
            if (pair.Key is YamlScalarNode scalar && string.Equals(scalar.Value, key, StringComparison.Ordinal)) {
                return pair.Value;
            }
        }
        return null;
    }

    private static string ReadEmbedded(Assembly assembly, string fileName) {
        var resourceName = ResourcePrefix + fileName + ".yml";
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"[DTOT-RESOURCE-MISSING] 未找到内嵌资源 '{resourceName}'；检查 Abstractions.Primitives.Utils.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string ReadExternal(IFileSystem fileSystem, string path, Assembly assembly, string fileName) {
        if (!fileSystem.FileExists(path)) {
            return ReadEmbedded(assembly, fileName);
        }

        using var stream = fileSystem.OpenRead(path);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string DescribeExternal(IFileSystem fileSystem, string path, string fileName) =>
        fileSystem.FileExists(path) ? path : $"embedded:{ResourcePrefix}{fileName}.yml";
}

/// <summary>已加载的 D-ToT 配置（图 + 策略）。</summary>
/// <param name="Graph">状态机图。</param>
/// <param name="Policy">L2 换向门策略。</param>
internal sealed record DToTGraphCatalog(DToTGraph Graph, DToTPolicy Policy);
