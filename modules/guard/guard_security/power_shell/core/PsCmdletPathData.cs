namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS cmdlet 路径参数配置数据 — 从内嵌 <c>resources/guard/ps_cmdlet_paths.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class PsCmdletPathData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.ps_cmdlet_paths.yml";

    private static readonly Lazy<PsCmdletPathData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private PsCmdletPathData(FrozenDictionary<string, PsCmdletPathConfig> cmdlets) {
        Cmdlets = cmdlets;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static PsCmdletPathData Default => SharedLazy.Value;

    /// <summary>cmdlet 规范名 → 路径参数配置。</summary>
    internal FrozenDictionary<string, PsCmdletPathConfig> Cmdlets { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static PsCmdletPathData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var map = SimpleYaml.TryGetMapping(root, "cmdlets", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'cmdlets'");

        var cmdlets = new Dictionary<string, PsCmdletPathConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode keyScalar || string.IsNullOrWhiteSpace(keyScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, "'cmdlets' 的 cmdlet 名必须是非空标量");
            }
            var name = keyScalar.Value;
            if (pair.Value is not YamlMappingNode configMap) {
                throw SimpleYaml.Fail(source, pair.Value, $"cmdlets.{name} 必须是映射");
            }
            if (!cmdlets.TryAdd(name, ParseConfig(configMap, name, source))) {
                throw SimpleYaml.Fail(source, pair.Key, $"cmdlet '{name}' 重复");
            }
        }

        if (cmdlets.Count == 0) {
            throw SimpleYaml.Fail(source, map, "'cmdlets' 不能为空");
        }
        return new PsCmdletPathData(cmdlets.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase));
    }

    private static PsCmdletPathConfig ParseConfig(YamlMappingNode map, string name, string source) {
        var operationRaw = SimpleYaml.RequireScalar(map, "operation", source);
        var operation = operationRaw.ToLowerInvariant() switch {
            "read" => FileOperationType.Read,
            "write" => FileOperationType.Write,
            _ => throw SimpleYaml.Fail(source, map,
                $"cmdlets.{name}.operation 非法，只允许 read / write，实际为 '{operationRaw}'"),
        };

        var positionalSkip = SimpleYaml.TryGetInt(map, "positional_skip", source) ?? 0;
        if (positionalSkip < 0) {
            throw SimpleYaml.Fail(source, map, $"cmdlets.{name}.positional_skip 不能为负数");
        }

        return new PsCmdletPathConfig {
            OperationType = operation,
            PathParams = ParseParamSet(map, "path_params", name, source),
            KnownSwitches = ParseParamSet(map, "known_switches", name, source),
            KnownValueParams = ParseParamSet(map, "known_value_params", name, source),
            LeafOnlyPathParams = ParseParamSet(map, "leaf_only_path_params", name, source),
            PositionalSkip = positionalSkip,
            OptionalWrite = ParseOptionalBool(map, name, source),
        };
    }

    private static FrozenSet<string> ParseParamSet(YamlMappingNode map, string key, string name, string source) {
        var values = SimpleYaml.GetScalarList(map, key, source);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (!set.Add(value)) {
                throw SimpleYaml.Fail(source, map, $"cmdlets.{name}.{key} 元素 '{value}' 重复");
            }
        }
        return set.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static bool ParseOptionalBool(YamlMappingNode map, string name, string source) {
        var raw = SimpleYaml.TryGetScalar(map, "optional_write");
        if (raw is null) return false;
        return raw.ToLowerInvariant() switch {
            "true" => true,
            "false" => false,
            _ => throw SimpleYaml.Fail(source, map,
                $"cmdlets.{name}.optional_write 必须是 true / false，实际为 '{raw}'"),
        };
    }

    private static PsCmdletPathData Load() {
        var assembly = typeof(PsCmdletPathData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
