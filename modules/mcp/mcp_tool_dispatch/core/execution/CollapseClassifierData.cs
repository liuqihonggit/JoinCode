namespace McpToolDispatch;

/// <summary>折叠分类器阈值配置。</summary>
internal sealed class CollapseThresholds {
    /// <summary>短文本长度阈值。</summary>
    public int ShortText { get; init; }
    /// <summary>长文本长度阈值。</summary>
    public int LongText { get; init; }
    /// <summary>列表项阈值。</summary>
    public int ListItem { get; init; }
    /// <summary>行数阈值。</summary>
    public int LineCount { get; init; }
    /// <summary>短文本最大行数。</summary>
    public int ShortTextMaxLines { get; init; }
    /// <summary>代码块折叠长度阈值。</summary>
    public int CodeBlockCollapse { get; init; }
    /// <summary>代码块占文本最小比例。</summary>
    public double CodeBlockMinRatio { get; init; }
    /// <summary>短预览最大长度。</summary>
    public int PreviewTextShort { get; init; }
    /// <summary>中预览最大长度。</summary>
    public int PreviewTextMedium { get; init; }
    /// <summary>图像折叠大小上限（字节）。</summary>
    public int ImageCollapseMaxBytes { get; init; }
}

/// <summary>折叠分类器文案模板。</summary>
internal sealed class CollapseTemplates {
    /// <summary>错误标题。</summary>
    public string ErrorTitle { get; init; } = "";
    /// <summary>JSON 标题。</summary>
    public string JsonTitle { get; init; } = "";
    /// <summary>代码块标题。</summary>
    public string CodeBlockTitle { get; init; } = "";
    /// <summary>表格标题。</summary>
    public string TableTitle { get; init; } = "";
    /// <summary>列表标题模板。</summary>
    public string ListTitle { get; init; } = "";
    /// <summary>长文本标题模板。</summary>
    public string LongTextTitle { get; init; } = "";
    /// <summary>图像标题模板。</summary>
    public string ImageTitle { get; init; } = "";
    /// <summary>图像预览模板。</summary>
    public string ImagePreview { get; init; } = "";
    /// <summary>二进制标题模板。</summary>
    public string BinaryTitle { get; init; } = "";
    /// <summary>二进制预览模板。</summary>
    public string BinaryPreview { get; init; } = "";
}

/// <summary>
/// MCP 折叠分类器配置数据 — 严格加载 <c>collapse_classifier.yml</c>，阈值/优先级/模式/模板/规则链单一数据源。
/// </summary>
internal sealed class CollapseClassifierData {
    internal const string ResourceName = "JoinCode.Mcp.ToolDispatch.collapse_classifier.yml";

    internal static readonly string[] KnownRuleIds = [
        "error", "image", "binary", "json", "code-block", "table", "list", "long-text", "short-text", "none"
    ];

    private static readonly Lazy<CollapseClassifierData> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private CollapseClassifierData(
        CollapseThresholds thresholds,
        FrozenDictionary<string, int> priorities,
        Regex codeBlockRegex,
        Regex tableRegex,
        Regex listRegex,
        CollapseTemplates templates,
        string[] chain) {
        Thresholds = thresholds;
        Priorities = priorities;
        CodeBlockRegex = codeBlockRegex;
        TableRegex = tableRegex;
        ListRegex = listRegex;
        Templates = templates;
        Chain = chain;
    }

    internal static CollapseClassifierData Default => Shared.Value;

    internal CollapseThresholds Thresholds { get; }
    internal FrozenDictionary<string, int> Priorities { get; }
    internal Regex CodeBlockRegex { get; }
    internal Regex TableRegex { get; }
    internal Regex ListRegex { get; }
    internal CollapseTemplates Templates { get; }
    internal string[] Chain { get; }

    internal int PriorityOf(string id) => Priorities.TryGetValue(id, out var value) ? value : 0;

    private static CollapseClassifierData Load() {
        var assembly = typeof(CollapseClassifierData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }

    internal static CollapseClassifierData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        EnsureOnlyKeys(root, ["schema_version", "thresholds", "priorities", "patterns", "templates", "chains"], source, "顶层");
        if (SimpleYaml.RequireScalar(root, "schema_version", source) != "1") {
            throw SimpleYaml.Fail(source, root, "schema_version 必须为 1");
        }
        var thresholds = ParseThresholds(root, source);
        var priorities = ParsePriorities(root, source);
        var (codeRegex, tableRegex, listRegex) = ParsePatterns(root, source);
        var templates = ParseTemplates(root, source);
        var chain = ParseChain(root, source);
        return new CollapseClassifierData(thresholds, priorities, codeRegex, tableRegex, listRegex, templates, chain);
    }

    private static CollapseThresholds ParseThresholds(YamlMappingNode root, string source) {
        var map = RequireMap(root, "thresholds", source);
        EnsureOnlyKeys(map, [
            "short_text", "long_text", "list_item", "line_count", "short_text_max_lines",
            "code_block_collapse", "code_block_min_ratio", "preview_text_short", "preview_text_medium", "image_collapse_max_bytes"
        ], source, "thresholds");
        var shortText = RequirePositiveInt(map, "short_text", source);
        var longText = RequirePositiveInt(map, "long_text", source);
        if (longText <= shortText) throw SimpleYaml.Fail(source, map, "thresholds.long_text 必须大于 short_text");
        var previewShort = RequirePositiveInt(map, "preview_text_short", source);
        var previewMedium = RequirePositiveInt(map, "preview_text_medium", source);
        if (previewShort < 3 || previewMedium < 3) throw SimpleYaml.Fail(source, map, "预览长度必须 >= 3");
        var ratioRaw = SimpleYaml.RequireScalar(map, "code_block_min_ratio", source);
        if (!double.TryParse(ratioRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio) || ratio <= 0 || ratio > 1) {
            throw SimpleYaml.Fail(source, map, $"thresholds.code_block_min_ratio 必须在 (0,1] 内，实际为 '{ratioRaw}'");
        }
        return new CollapseThresholds {
            ShortText = shortText,
            LongText = longText,
            ListItem = RequirePositiveInt(map, "list_item", source),
            LineCount = RequirePositiveInt(map, "line_count", source),
            ShortTextMaxLines = RequirePositiveInt(map, "short_text_max_lines", source),
            CodeBlockCollapse = RequirePositiveInt(map, "code_block_collapse", source),
            CodeBlockMinRatio = ratio,
            PreviewTextShort = previewShort,
            PreviewTextMedium = previewMedium,
            ImageCollapseMaxBytes = RequirePositiveInt(map, "image_collapse_max_bytes", source)
        };
    }

    private static FrozenDictionary<string, int> ParsePriorities(YamlMappingNode root, string source) {
        var map = RequireMap(root, "priorities", source);
        string[] keys = [
            "error", "image", "binary", "json", "code_block", "table", "list",
            "long_text", "short_text_medium", "short_text", "none"
        ];
        EnsureOnlyKeys(map, keys, source, "priorities");
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var key in keys) {
            var value = RequireInt(map, key, source, "priorities");
            if (value < 0 || value > 100) throw SimpleYaml.Fail(source, map, $"priorities.{key} 必须在 [0,100] 内");
            result[key] = value;
        }
        return result.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static (Regex CodeBlock, Regex Table, Regex List) ParsePatterns(YamlMappingNode root, string source) {
        var map = RequireMap(root, "patterns", source);
        EnsureOnlyKeys(map, ["code_block", "table", "list", "list_multiline"], source, "patterns");
        var listMultilineRaw = SimpleYaml.RequireScalar(map, "list_multiline", source);
        if (!bool.TryParse(listMultilineRaw, out var listMultiline)) {
            throw SimpleYaml.Fail(source, map, $"patterns.list_multiline 必须为 true/false，实际为 '{listMultilineRaw}'");
        }
        var timeout = FeatureFlagCatalog.GetTimeSpan("SecurityPatternsData.RegexTimeoutMs");
        var codeRegex = CompilePattern(SimpleYaml.RequireScalar(map, "code_block", source), RegexOptions.None, timeout, source, map, "patterns.code_block");
        var tableRegex = CompilePattern(SimpleYaml.RequireScalar(map, "table", source), RegexOptions.None, timeout, source, map, "patterns.table");
        var listOptions = listMultiline ? RegexOptions.Multiline : RegexOptions.None;
        var listRegex = CompilePattern(SimpleYaml.RequireScalar(map, "list", source), listOptions, timeout, source, map, "patterns.list");
        return (codeRegex, tableRegex, listRegex);
    }

    private static Regex CompilePattern(string pattern, RegexOptions options, TimeSpan timeout, string source, YamlNode node, string scope) {
        if (string.IsNullOrEmpty(pattern)) throw SimpleYaml.Fail(source, node, $"缺少必填模式 '{scope}'");
        try {
            return new Regex(pattern, options | RegexOptions.Compiled, timeout);
        } catch (ArgumentException ex) {
            throw SimpleYaml.Fail(source, node, $"{scope} 正则非法: {ex.Message}");
        }
    }

    private static CollapseTemplates ParseTemplates(YamlMappingNode root, string source) {
        var map = RequireMap(root, "templates", source);
        string[] keys = [
            "error_title", "json_title", "code_block_title", "table_title", "list_title", "long_text_title",
            "image_title", "image_preview", "binary_title", "binary_preview"
        ];
        EnsureOnlyKeys(map, keys, source, "templates");
        var templates = new CollapseTemplates {
            ErrorTitle = RequireScalar(map, "error_title", source),
            JsonTitle = RequireScalar(map, "json_title", source),
            CodeBlockTitle = RequireScalar(map, "code_block_title", source),
            TableTitle = RequireScalar(map, "table_title", source),
            ListTitle = RequirePlaceholders(map, "list_title", source, ["{count}"]),
            LongTextTitle = RequirePlaceholders(map, "long_text_title", source, ["{length}", "{lineCount}"]),
            ImageTitle = RequirePlaceholders(map, "image_title", source, ["{size}"]),
            ImagePreview = RequirePlaceholders(map, "image_preview", source, ["{mime}", "{size}"]),
            BinaryTitle = RequirePlaceholders(map, "binary_title", source, ["{size}"]),
            BinaryPreview = RequirePlaceholders(map, "binary_preview", source, ["{size}"])
        };
        return templates;
    }

    private static string[] ParseChain(YamlMappingNode root, string source) {
        var chains = RequireMap(root, "chains", source);
        EnsureOnlyKeys(chains, ["classify"], source, "chains");
        var chain = SimpleYaml.GetScalarList(chains, "classify", source);
        if (chain.Count == 0) throw SimpleYaml.Fail(source, chains, "chains.classify 不允许为空");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in chain) {
            if (!KnownRuleIds.Contains(id, StringComparer.Ordinal)) throw SimpleYaml.Fail(source, chains, $"chains.classify 包含未知规则 '{id}'");
            if (!seen.Add(id)) throw SimpleYaml.Fail(source, chains, $"chains.classify 规则 '{id}' 重复");
        }
        return chain.ToArray();
    }

    private static string RequirePlaceholders(YamlMappingNode map, string key, string source, IReadOnlyList<string> required) {
        var value = RequireScalar(map, key, source);
        foreach (var placeholder in required) {
            if (!value.Contains(placeholder, StringComparison.Ordinal)) {
                throw SimpleYaml.Fail(source, map, $"templates.{key} 缺少占位符 '{placeholder}'");
            }
        }
        return value;
    }

    private static string RequireScalar(YamlMappingNode map, string key, string source) {
        var value = SimpleYaml.RequireScalar(map, key, source);
        if (string.IsNullOrWhiteSpace(value)) throw SimpleYaml.Fail(source, map, $"'{key}' 不允许为空");
        return value;
    }

    private static YamlMappingNode RequireMap(YamlMappingNode parent, string key, string source) {
        return SimpleYaml.TryGetMapping(parent, key, source)
            ?? throw SimpleYaml.Fail(source, parent, $"缺少必填字段 '{key}'");
    }

    private static int RequirePositiveInt(YamlMappingNode map, string key, string source) {
        var value = SimpleYaml.TryGetInt(map, key, source) ?? throw SimpleYaml.Fail(source, map, $"缺少必填字段 '{key}'");
        if (value <= 0) throw SimpleYaml.Fail(source, map, $"'{key}' 必须为正整数");
        return value;
    }

    private static int RequireInt(YamlMappingNode map, string key, string source, string scope) {
        return SimpleYaml.TryGetInt(map, key, source)
            ?? throw SimpleYaml.Fail(source, map, $"{scope}.{key} 必填且必须为整数");
    }

    private static void EnsureOnlyKeys(YamlMappingNode map, IReadOnlyList<string> allowed, string source, string scope) {
        foreach (var key in map.Children.Keys) {
            if (key is not YamlScalarNode scalar || scalar.Value is null || !allowed.Contains(scalar.Value, StringComparer.Ordinal)) {
                throw SimpleYaml.Fail(source, map, $"{scope} 包含未知字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
    }
}