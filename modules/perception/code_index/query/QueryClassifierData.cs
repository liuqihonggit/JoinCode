namespace JoinCode.CodeIndex.Query;

/// <summary>
/// 代码索引查询分类关键词 — 从内嵌 <c>resources/perception/query_keywords.yml</c> 读取。
/// <para>词表改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class QueryClassifierData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.CodeIndex.query_keywords.yml";

    private static readonly Lazy<QueryClassifierData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private QueryClassifierData(FrozenSet<string> symbolKeywords, FrozenSet<string> semanticKeywords) {
        SymbolKeywords = symbolKeywords;
        SemanticKeywords = semanticKeywords;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static QueryClassifierData Default => SharedLazy.Value;

    /// <summary>符号型查询关键词。</summary>
    internal FrozenSet<string> SymbolKeywords { get; }

    /// <summary>语义型查询关键词。</summary>
    internal FrozenSet<string> SemanticKeywords { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static QueryClassifierData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new QueryClassifierData(
            ParseKeywordSet(root, "symbol_keywords", source),
            ParseKeywordSet(root, "semantic_keywords", source));
    }

    private static FrozenSet<string> ParseKeywordSet(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }

        var keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (string.IsNullOrWhiteSpace(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素不能为空");
            }
            if (!keywords.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素 '{value}' 重复");
            }
        }
        return keywords.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static QueryClassifierData Load() {
        var assembly = typeof(QueryClassifierData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[YAML-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 CodeIndex.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
