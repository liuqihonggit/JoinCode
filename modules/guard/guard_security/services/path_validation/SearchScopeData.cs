namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// 搜索范围规则数据 — 从内嵌 <c>resources/guard/search_scope.yml</c> 读取搜索命令 / 危险标志 / 过大路径前缀。
/// <para>
/// 规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed）。
/// 空表、重复命令/标志、非序列的标志列表都在启动时直接失败。
/// </para>
/// </summary>
public sealed class SearchScopeData {
    /// <summary>内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.Guard.search_scope.yml";

    private const string SearchCommandsKey = "search_commands";
    private const string DangerousFlagsKey = "dangerous_flags";
    private const string PathPrefixesKey = "excessive_path_prefixes";

    private static readonly Lazy<SearchScopeData> SharedLazy =
        new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private SearchScopeData(
        FrozenSet<string> searchCommands,
        FrozenDictionary<string, FrozenSet<string>> dangerousFlags,
        FrozenSet<string> excessivePathPrefixes) {
        SearchCommands = searchCommands;
        DangerousFlags = dangerousFlags;
        ExcessivePathPrefixes = excessivePathPrefixes;
    }

    /// <summary>内嵌默认数据。</summary>
    public static SearchScopeData Default => SharedLazy.Value;

    /// <summary>需要做搜索范围检查的命令（大小写不敏感）。</summary>
    public FrozenSet<string> SearchCommands { get; }

    /// <summary>命令 → 危险标志（会忽略忽略规则 / 无限递归）。</summary>
    public FrozenDictionary<string, FrozenSet<string>> DangerousFlags { get; }

    /// <summary>过大搜索路径前缀（大小写不敏感）。</summary>
    public FrozenSet<string> ExcessivePathPrefixes { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    public static SearchScopeData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new SearchScopeData(
            ParseStringSet(root, SearchCommandsKey, source),
            ParseDangerousFlags(root, source),
            ParseStringSet(root, PathPrefixesKey, source));
    }

    private static FrozenSet<string> ParseStringSet(YamlMappingNode root, string key, string source) {
        var sequence = SimpleYaml.TryGetSequence(root, key, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in sequence.Children) {
            if (child is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value)) {
                throw SimpleYaml.Fail(source, child, $"'{key}' 的元素必须是非空标量");
            }
            if (!seen.Add(scalar.Value)) {
                throw SimpleYaml.Fail(source, child, $"'{key}' 元素 '{scalar.Value}' 重复");
            }
        }

        if (seen.Count == 0) {
            throw SimpleYaml.Fail(source, sequence, $"'{key}' 不能为空");
        }
        return seen.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static FrozenDictionary<string, FrozenSet<string>> ParseDangerousFlags(
        YamlMappingNode root, string source) {
        var map = SimpleYaml.TryGetMapping(root, DangerousFlagsKey, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{DangerousFlagsKey}'");

        var entries = new Dictionary<string, FrozenSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode keyScalar || string.IsNullOrWhiteSpace(keyScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, $"'{DangerousFlagsKey}' 的命令名必须是非空标量");
            }

            if (pair.Value is not YamlSequenceNode flagSequence) {
                throw SimpleYaml.Fail(source, pair.Value,
                    $"'{DangerousFlagsKey}.{keyScalar.Value}' 必须是序列（没有标志时写空序列 []）");
            }

            var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var flagNode in flagSequence.Children) {
                if (flagNode is not YamlScalarNode flagScalar || string.IsNullOrWhiteSpace(flagScalar.Value)) {
                    throw SimpleYaml.Fail(source, flagNode,
                        $"'{DangerousFlagsKey}.{keyScalar.Value}' 的标志必须是非空标量");
                }
                if (!flags.Add(flagScalar.Value)) {
                    throw SimpleYaml.Fail(source, flagNode,
                        $"'{DangerousFlagsKey}.{keyScalar.Value}' 标志 '{flagScalar.Value}' 重复");
                }
            }

            if (!entries.TryAdd(keyScalar.Value, flags.ToFrozenSet(StringComparer.OrdinalIgnoreCase))) {
                throw SimpleYaml.Fail(source, pair.Key, $"'{DangerousFlagsKey}' 命令 '{keyScalar.Value}' 重复");
            }
        }

        if (entries.Count == 0) {
            throw SimpleYaml.Fail(source, map, $"'{DangerousFlagsKey}' 不能为空");
        }
        return entries.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static SearchScopeData Load() {
        var assembly = typeof(SearchScopeData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
