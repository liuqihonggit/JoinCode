namespace JoinCode.Gh;

/// <summary>gh CLI 别名映射模式。</summary>
internal enum GhAliasKind {
    /// <summary>固定值（--auto → auto_merge=true）。</summary>
    FixedValue,
    /// <summary>取下一 token 作为值（--job 456 → job_id=456）。</summary>
    TakeNextToken,
    /// <summary>仅重命名，值按内联值或布尔 flag 处理（--enable-issues → has_issues=true）。</summary>
    RenameOnly,
}

/// <summary>系统 gh CLI 别名描述。</summary>
/// <param name="TargetKey">jcc 工具参数名。</param>
/// <param name="FixedValue">固定值（仅 <see cref="GhAliasKind.FixedValue"/> 模式非 null）。</param>
/// <param name="Kind">映射模式。</param>
internal sealed record GhAliasSpec(string TargetKey, string? FixedValue, GhAliasKind Kind);

/// <summary>
/// jcc gh 子命令数据表 — 从内嵌 <c>resources/tools/gh_cli.yml</c> 读取。
/// <para>别名/子分组改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class GhAliasData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Gh.gh_cli.yml";

    private static readonly Lazy<GhAliasData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private GhAliasData(
        FrozenSet<string> singleLevelGroups,
        FrozenDictionary<string, FrozenSet<string>> threeLevelSubGroups,
        FrozenDictionary<string, string> commandAliases,
        FrozenDictionary<string, FrozenDictionary<string, GhAliasSpec>> longAliases,
        FrozenDictionary<string, FrozenDictionary<char, GhAliasSpec>> shortAliases,
        FrozenDictionary<string, FrozenDictionary<char, string>> shortOptions,
        FrozenSet<string> apiTopSegments) {
        SingleLevelGroups = singleLevelGroups;
        ThreeLevelSubGroups = threeLevelSubGroups;
        CommandAliases = commandAliases;
        LongAliases = longAliases;
        ShortAliases = shortAliases;
        ShortOptions = shortOptions;
        ApiTopSegments = apiTopSegments;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static GhAliasData Default => SharedLazy.Value;

    /// <summary>单级命令分组（工具名即 <c>gh_{group}</c>）。</summary>
    internal FrozenSet<string> SingleLevelGroups { get; }

    /// <summary>三级命令子分组：group → 子分组集合。</summary>
    internal FrozenDictionary<string, FrozenSet<string>> ThreeLevelSubGroups { get; }

    /// <summary>命令名别名：非规范工具名 → 规范工具名。</summary>
    internal FrozenDictionary<string, string> CommandAliases { get; }

    /// <summary>长选项别名：工具名 → (选项名 → 别名描述)。</summary>
    internal FrozenDictionary<string, FrozenDictionary<string, GhAliasSpec>> LongAliases { get; }

    /// <summary>短选项固定值别名：工具名 → (短选项 → 别名描述)。</summary>
    internal FrozenDictionary<string, FrozenDictionary<char, GhAliasSpec>> ShortAliases { get; }

    /// <summary>短选项歧义映射：工具名 → (短选项 → 长参数名)。</summary>
    internal FrozenDictionary<string, FrozenDictionary<char, string>> ShortOptions { get; }

    /// <summary>GitHub REST API 顶层路径段。</summary>
    internal FrozenSet<string> ApiTopSegments { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static GhAliasData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new GhAliasData(
            ParseStringSet(root, "single_level_groups", source),
            ParseNestedStringSets(root, "three_level_sub_groups", source),
            ParseScalarMap(root, "command_aliases", source),
            ParseAliasGroups(root, "long_aliases", source),
            ParseShortAliasGroups(root, "short_aliases", source),
            ParseShortOptions(root, "short_options", source),
            ParseStringSet(root, "api_top_segments", source));
    }

    private static FrozenSet<string> ParseStringSet(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (!set.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素 '{value}' 重复");
            }
        }
        return set.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static FrozenDictionary<string, FrozenSet<string>> ParseNestedStringSets(
        YamlMappingNode root, string key, string source) {
        var map = SimpleYaml.TryGetMapping(root, key, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'");
        if (map.Children.Count == 0) {
            throw SimpleYaml.Fail(source, map, $"'{key}' 不能为空");
        }

        var result = new Dictionary<string, FrozenSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map.Children) {
            var name = RequireKey(pair.Key, source, key);
            var sequence = pair.Value as YamlSequenceNode
                ?? throw SimpleYaml.Fail(source, pair.Value, $"{key}.{name} 必须是序列");
            var subs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in sequence.Children) {
                var value = (node as YamlScalarNode)?.Value;
                if (string.IsNullOrWhiteSpace(value)) {
                    throw SimpleYaml.Fail(source, node, $"{key}.{name} 的元素必须是非空标量");
                }
                if (!subs.Add(value)) {
                    throw SimpleYaml.Fail(source, node, $"{key}.{name} 元素 '{value}' 重复");
                }
            }
            if (subs.Count == 0) {
                throw SimpleYaml.Fail(source, sequence, $"{key}.{name} 不能为空");
            }
            if (!result.TryAdd(name, subs.ToFrozenSet(StringComparer.OrdinalIgnoreCase))) {
                throw SimpleYaml.Fail(source, pair.Key, $"{key} 的键 '{name}' 重复");
            }
        }
        return result.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static FrozenDictionary<string, string> ParseScalarMap(
        YamlMappingNode root, string key, string source) {
        var map = SimpleYaml.TryGetMapping(root, key, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'");

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in map.Children) {
            var name = RequireKey(pair.Key, source, key);
            var value = (pair.Value as YamlScalarNode)?.Value;
            if (string.IsNullOrWhiteSpace(value)) {
                throw SimpleYaml.Fail(source, pair.Value, $"{key}.{name} 必须是非空标量");
            }
            if (!result.TryAdd(name, value)) {
                throw SimpleYaml.Fail(source, pair.Key, $"{key} 的键 '{name}' 重复");
            }
        }
        return result.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static FrozenDictionary<string, FrozenDictionary<string, GhAliasSpec>> ParseAliasGroups(
        YamlMappingNode root, string key, string source) {
        var map = RequireMapping(root, key, source);
        var result = new Dictionary<string, FrozenDictionary<string, GhAliasSpec>>(StringComparer.Ordinal);
        foreach (var pair in map.Children) {
            var tool = RequireKey(pair.Key, source, key);
            var specs = new Dictionary<string, GhAliasSpec>(StringComparer.OrdinalIgnoreCase);
            foreach (var (aliasKey, spec) in ParseAliasEntries(pair.Value, source, $"{key}.{tool}")) {
                if (!specs.TryAdd(aliasKey, spec)) {
                    throw SimpleYaml.Fail(source, pair.Value, $"{key}.{tool} 的别名 '{aliasKey}' 重复");
                }
            }
            if (!result.TryAdd(tool, specs.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase))) {
                throw SimpleYaml.Fail(source, pair.Key, $"{key} 的工具 '{tool}' 重复");
            }
        }
        return result.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static FrozenDictionary<string, FrozenDictionary<char, GhAliasSpec>> ParseShortAliasGroups(
        YamlMappingNode root, string key, string source) {
        var map = RequireMapping(root, key, source);
        var result = new Dictionary<string, FrozenDictionary<char, GhAliasSpec>>(StringComparer.Ordinal);
        foreach (var pair in map.Children) {
            var tool = RequireKey(pair.Key, source, key);
            var specs = new Dictionary<char, GhAliasSpec>();
            foreach (var (aliasKey, spec) in ParseAliasEntries(pair.Value, source, $"{key}.{tool}")) {
                var shortKey = RequireChar(aliasKey, source, pair.Value, $"{key}.{tool}");
                if (!specs.TryAdd(shortKey, spec)) {
                    throw SimpleYaml.Fail(source, pair.Value, $"{key}.{tool} 的短选项 '{shortKey}' 重复");
                }
            }
            if (!result.TryAdd(tool, specs.ToFrozenDictionary())) {
                throw SimpleYaml.Fail(source, pair.Key, $"{key} 的工具 '{tool}' 重复");
            }
        }
        return result.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static IEnumerable<(string Key, GhAliasSpec Spec)> ParseAliasEntries(
        YamlNode node, string source, string path) {
        var sequence = node as YamlSequenceNode
            ?? throw SimpleYaml.Fail(source, node, $"{path} 必须是序列");
        if (sequence.Children.Count == 0) {
            throw SimpleYaml.Fail(source, sequence, $"{path} 不能为空");
        }

        foreach (var child in sequence.Children) {
            var entry = child as YamlMappingNode
                ?? throw SimpleYaml.Fail(source, child, $"{path} 的元素必须是映射");
            var aliasKey = SimpleYaml.RequireScalar(entry, "key", source);
            var target = SimpleYaml.RequireScalar(entry, "target", source);
            var kindRaw = SimpleYaml.RequireScalar(entry, "kind", source);
            if (!Enum.TryParse<GhAliasKind>(kindRaw, ignoreCase: true, out var kind)) {
                throw SimpleYaml.Fail(source, entry, $"{path}.{aliasKey} 的 kind '{kindRaw}' 不是合法值");
            }
            var value = SimpleYaml.TryGetScalar(entry, "value");
            if (kind == GhAliasKind.FixedValue && value is null) {
                throw SimpleYaml.Fail(source, entry, $"{path}.{aliasKey} 为 FixedValue 时必须提供 value");
            }
            yield return (aliasKey, new GhAliasSpec(target, value, kind));
        }
    }

    private static FrozenDictionary<string, FrozenDictionary<char, string>> ParseShortOptions(
        YamlMappingNode root, string key, string source) {
        var map = RequireMapping(root, key, source);
        var result = new Dictionary<string, FrozenDictionary<char, string>>(StringComparer.Ordinal);
        foreach (var pair in map.Children) {
            var tool = RequireKey(pair.Key, source, key);
            var inner = pair.Value as YamlMappingNode
                ?? throw SimpleYaml.Fail(source, pair.Value, $"{key}.{tool} 必须是映射");
            var options = new Dictionary<char, string>();
            foreach (var option in inner.Children) {
                var optionKey = RequireKey(option.Key, source, $"{key}.{tool}");
                var longName = (option.Value as YamlScalarNode)?.Value;
                if (string.IsNullOrWhiteSpace(longName)) {
                    throw SimpleYaml.Fail(source, option.Value, $"{key}.{tool}.{optionKey} 必须是非空标量");
                }
                var shortKey = RequireChar(optionKey, source, option.Key, $"{key}.{tool}");
                if (!options.TryAdd(shortKey, longName)) {
                    throw SimpleYaml.Fail(source, option.Key, $"{key}.{tool} 的短选项 '{shortKey}' 重复");
                }
            }
            if (!result.TryAdd(tool, options.ToFrozenDictionary())) {
                throw SimpleYaml.Fail(source, pair.Key, $"{key} 的工具 '{tool}' 重复");
            }
        }
        return result.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static YamlMappingNode RequireMapping(YamlMappingNode root, string key, string source) {
        var map = SimpleYaml.TryGetMapping(root, key, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'");
        if (map.Children.Count == 0) {
            throw SimpleYaml.Fail(source, map, $"'{key}' 不能为空");
        }
        return map;
    }

    private static string RequireKey(YamlNode node, string source, string path) {
        var value = (node as YamlScalarNode)?.Value;
        if (string.IsNullOrWhiteSpace(value)) {
            throw SimpleYaml.Fail(source, node, $"{path} 的键必须是非空标量");
        }
        return value;
    }

    private static char RequireChar(string value, string source, YamlNode node, string path) {
        if (value.Length != 1) {
            throw SimpleYaml.Fail(source, node, $"{path} 的短选项 '{value}' 必须是单个字符");
        }
        return value[0];
    }

    private static GhAliasData Load() {
        var assembly = typeof(GhAliasData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[YAML-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 gh.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
