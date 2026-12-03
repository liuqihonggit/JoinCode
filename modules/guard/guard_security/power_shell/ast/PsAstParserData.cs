namespace JoinCode.Guard.Security.PowerShell;

/// <summary>
/// PS AST 解析器词表数据 — 从内嵌 <c>resources/guard/ps_ast_parser.yml</c> 读取。
/// <para>词表改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class PsAstParserData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.ps_ast_parser.yml";

    private static readonly Lazy<PsAstParserData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private PsAstParserData(
        FrozenSet<string> transientErrorIds,
        FrozenSet<string> psExecutableNames,
        FrozenSet<char> altParamPrefixes) {
        TransientErrorIds = transientErrorIds;
        PsExecutableNames = psExecutableNames;
        AltParamPrefixes = altParamPrefixes;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static PsAstParserData Default => SharedLazy.Value;

    /// <summary>可重试的临时性错误 ID（区分大小写）。</summary>
    internal FrozenSet<string> TransientErrorIds { get; }

    /// <summary>PowerShell 可执行文件名（大小写不敏感）。</summary>
    internal FrozenSet<string> PsExecutableNames { get; }

    /// <summary>替代参数前缀字符。</summary>
    internal FrozenSet<char> AltParamPrefixes { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static PsAstParserData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);

        var errorIds = SimpleYaml.GetScalarList(root, "transient_error_ids", source);
        EnsureNotEmpty(errorIds, "transient_error_ids", source, root);
        EnsureNoDuplicate(errorIds, "transient_error_ids", source, root, StringComparer.Ordinal);

        var executables = SimpleYaml.GetScalarList(root, "ps_executable_names", source);
        EnsureNotEmpty(executables, "ps_executable_names", source, root);
        EnsureNoDuplicate(executables, "ps_executable_names", source, root, StringComparer.OrdinalIgnoreCase);

        var prefixValues = SimpleYaml.GetScalarList(root, "alt_param_prefixes", source);
        EnsureNotEmpty(prefixValues, "alt_param_prefixes", source, root);
        var prefixes = new HashSet<char>();
        foreach (var value in prefixValues) {
            if (value.Length != 1) {
                throw SimpleYaml.Fail(source, root, $"'alt_param_prefixes' 元素 '{value}' 必须是单个字符");
            }
            if (!prefixes.Add(value[0])) {
                throw SimpleYaml.Fail(source, root, $"'alt_param_prefixes' 元素 '{value}' 重复");
            }
        }

        return new PsAstParserData(
            errorIds.ToFrozenSet(StringComparer.Ordinal),
            executables.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
            prefixes.ToFrozenSet());
    }

    private static void EnsureNotEmpty(
        IReadOnlyList<string> values, string key, string source, YamlMappingNode root) {
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }
    }

    private static void EnsureNoDuplicate(
        IReadOnlyList<string> values, string key, string source, YamlMappingNode root, IEqualityComparer<string> comparer) {
        var seen = new HashSet<string>(comparer);
        foreach (var value in values) {
            if (!seen.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素 '{value}' 重复");
            }
        }
    }

    private static PsAstParserData Load() {
        var assembly = typeof(PsAstParserData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
