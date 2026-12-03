namespace McpToolDispatch;

/// <summary>
/// 语义检索重排序停用词 — 从内嵌 <c>resources/mcp/semantic_stopwords.yml</c> 读取。
/// <para>词表改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class SemanticSearchRerankerData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.McpToolDispatch.semantic_stopwords.yml";

    private static readonly Lazy<SemanticSearchRerankerData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private SemanticSearchRerankerData(FrozenSet<string> stopWords) {
        StopWords = stopWords;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static SemanticSearchRerankerData Default => SharedLazy.Value;

    /// <summary>停用词集合。</summary>
    internal FrozenSet<string> StopWords { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static SemanticSearchRerankerData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var values = SimpleYaml.GetScalarList(root, "stop_words", source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'stop_words'（不允许为空）");
        }

        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (string.IsNullOrWhiteSpace(value)) {
                throw SimpleYaml.Fail(source, root, "'stop_words' 元素不能为空");
            }
            if (!words.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'stop_words' 元素 '{value}' 重复");
            }
        }
        return new SemanticSearchRerankerData(words.ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }

    private static SemanticSearchRerankerData Load() {
        var assembly = typeof(SemanticSearchRerankerData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[YAML-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 McpToolDispatch.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
