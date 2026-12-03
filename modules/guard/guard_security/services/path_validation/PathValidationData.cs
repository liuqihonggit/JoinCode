namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// 路径验证规则数据 — 从内嵌 <c>resources/guard/path_validation.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class PathValidationData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.path_validation.yml";

    private static readonly Lazy<PathValidationData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private PathValidationData(FrozenDictionary<string, string> escapePatterns, FrozenSet<string> dangerousPrefixes) {
        EscapePatterns = escapePatterns;
        DangerousPrefixes = dangerousPrefixes;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static PathValidationData Default => SharedLazy.Value;

    /// <summary>路径逃逸模式 → 拒绝说明（大小写不敏感）。</summary>
    internal FrozenDictionary<string, string> EscapePatterns { get; }

    /// <summary>危险系统目录前缀（大小写不敏感）。</summary>
    internal FrozenSet<string> DangerousPrefixes { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static PathValidationData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var patternMap = SimpleYaml.TryGetMapping(root, "escape_patterns", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'escape_patterns'（不允许为空）");
        var entries = SimpleYaml.GetScalarEntries(patternMap, "escape_patterns", source);
        if (entries.Count == 0) {
            throw SimpleYaml.Fail(source, patternMap, "缺少必填字段 'escape_patterns'（不允许为空）");
        }

        var patterns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in entries) {
            if (string.IsNullOrWhiteSpace(pair.Value)) {
                throw SimpleYaml.Fail(source, patternMap, $"'escape_patterns' 中 '{pair.Key}' 的说明不能为空");
            }
            if (!patterns.TryAdd(pair.Key, pair.Value)) {
                throw SimpleYaml.Fail(source, patternMap, $"'escape_patterns' 元素 '{pair.Key}' 重复");
            }
        }

        var prefixValues = SimpleYaml.GetScalarList(root, "dangerous_prefixes", source);
        if (prefixValues.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'dangerous_prefixes'（不允许为空）");
        }

        var prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in prefixValues) {
            if (!prefixes.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'dangerous_prefixes' 元素 '{value}' 重复");
            }
        }

        return new PathValidationData(
            patterns.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
            prefixes.ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }

    private static PathValidationData Load() {
        var assembly = typeof(PathValidationData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
