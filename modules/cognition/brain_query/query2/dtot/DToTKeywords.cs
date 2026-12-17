namespace Core.Query.DToT;

/// <summary>
/// D-ToT 确定性文本启发式的词表 — 从 <c>resources/dtot/keywords.yml</c> 读取。
/// <para>
/// 任务语义判定、检索关键词提取、S3 意图解析全部以这里为唯一数据源；
/// 改词表只改 yml，C# 只保留「如何用这些词」的算法。
/// </para>
/// </summary>
internal sealed class DToTKeywordCatalog {
    private static readonly Lazy<DToTKeywordCatalog> SharedLazy = new(LoadEmbedded, LazyThreadSafetyMode.ExecutionAndPublication);

    private DToTKeywordCatalog(
        IReadOnlyList<string> taskVerbs,
        IReadOnlyList<string> codeMarkers,
        IReadOnlyList<string> genericWords,
        IReadOnlyList<string> genericFileNames,
        IReadOnlyDictionary<string, IReadOnlyList<string>> intentKeywords,
        IReadOnlyDictionary<string, char> choicePrefixes,
        IReadOnlyList<string> intentPriority,
        IReadOnlyList<string> directionChoicePrefixes,
        IReadOnlyList<string> directionChoicePhrases,
        int maxKeywords,
        int cjkGramLength) {
        TaskVerbs = taskVerbs;
        CodeMarkers = codeMarkers;
        GenericWords = genericWords;
        GenericFileNames = genericFileNames;
        IntentKeywords = intentKeywords;
        ChoicePrefixes = choicePrefixes;
        IntentPriority = intentPriority;
        DirectionChoicePrefixes = directionChoicePrefixes;
        DirectionChoicePhrases = directionChoicePhrases;
        MaxKeywords = maxKeywords;
        CjkGramLength = cjkGramLength;
    }

    /// <summary>内嵌默认词表（跳过外部覆盖）。</summary>
    public static DToTKeywordCatalog Default => SharedLazy.Value;

    /// <summary>任务语义动词。</summary>
    public IReadOnlyList<string> TaskVerbs { get; }

    /// <summary>代码标记（出现即视为任务语义）。</summary>
    public IReadOnlyList<string> CodeMarkers { get; }

    /// <summary>检索关键词过滤表（区分度低，命中不采用）。</summary>
    public IReadOnlyList<string> GenericWords { get; }

    /// <summary>通用仓库文件名过滤表（大小写不敏感；如 README.md 不构成实现证据）。</summary>
    public IReadOnlyList<string> GenericFileNames { get; }

    /// <summary>意图关键词表（键为 yml 的意图名：purpose / defect / requirement_change）。</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> IntentKeywords { get; }

    /// <summary>意图序号前缀（如 <c>1</c> → purpose）。</summary>
    public IReadOnlyDictionary<string, char> ChoicePrefixes { get; }

    /// <summary>意图关键词匹配优先级（靠前优先）。</summary>
    public IReadOnlyList<string> IntentPriority { get; }

    /// <summary>方向确认前缀（带圈序号；不抢占 S3 的 1/2/3 意图序号）。</summary>
    public IReadOnlyList<string> DirectionChoicePrefixes { get; }

    /// <summary>方向确认选项短语（诚实模块提示的选项原文，如「继续上述目标」）。</summary>
    public IReadOnlyList<string> DirectionChoicePhrases { get; }

    /// <summary>关键词提取上限。</summary>
    public int MaxKeywords { get; }

    /// <summary>中文滑窗长度。</summary>
    public int CjkGramLength { get; }

    /// <summary>按 <c>JCC_DTOT_DIR</c> 加载词表（外部同名文件整体覆盖内嵌）。</summary>
    public static DToTKeywordCatalog Load(IFileSystem fileSystem, string? externalDirectory) {
        ArgumentNullException.ThrowIfNull(fileSystem);
        var source = DToTResources.Resolve(fileSystem, externalDirectory, "keywords", out var text);
        return Parse(text, source);
    }

    private static DToTKeywordCatalog LoadEmbedded() =>
        Parse(DToTResources.ReadEmbedded(typeof(SimpleYaml).Assembly, "keywords"), $"embedded:{DToTResources.Prefix}keywords.yml");

    /// <summary>解析词表 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识。</param>
    public static DToTKeywordCatalog Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);

        var intentMap = SimpleYaml.TryGetMapping(root, "intent_keywords", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'intent_keywords'");
        var intentKeywords = ParseIntentKeywords(intentMap, source);
        if (intentKeywords.Count == 0) {
            throw SimpleYaml.Fail(source, intentMap, "intent_keywords 不能为空");
        }

        var prefixMap = SimpleYaml.TryGetMapping(root, "choice_prefixes", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'choice_prefixes'");
        var choicePrefixes = ParseChoicePrefixes(prefixMap, intentKeywords, source);

        var intentPriority = ParseIntentPriority(root, intentKeywords, source);

        return new DToTKeywordCatalog(
            SimpleYaml.GetScalarList(root, "task_verbs", source),
            SimpleYaml.GetScalarList(root, "code_markers", source),
            SimpleYaml.GetScalarList(root, "generic_words", source),
            SimpleYaml.GetScalarList(root, "generic_file_names", source),
            intentKeywords.ToFrozenDictionary(StringComparer.Ordinal),
            choicePrefixes.ToFrozenDictionary(StringComparer.Ordinal),
            intentPriority,
            SimpleYaml.GetScalarList(root, "direction_choice_prefixes", source),
            SimpleYaml.GetScalarList(root, "direction_choice_phrases", source),
            SimpleYaml.TryGetInt(root, "max_keywords", source) ?? 8,
            SimpleYaml.TryGetInt(root, "cjk_gram_length", source) ?? 4);
    }

    private static Dictionary<string, IReadOnlyList<string>> ParseIntentKeywords(YamlMappingNode intentMap, string source) {
        var intentKeywords = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var pair in intentMap.Children) {
            if (pair.Key is not YamlScalarNode keyScalar || string.IsNullOrWhiteSpace(keyScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, "intent_keywords 的键必须是非空标量");
            }

            var keywords = SimpleYaml.GetScalarList(intentMap, keyScalar.Value, source);
            if (keywords.Count == 0) {
                throw SimpleYaml.Fail(source, pair.Value, $"intent_keywords.{keyScalar.Value} 不能为空");
            }
            intentKeywords[keyScalar.Value] = keywords;
        }
        return intentKeywords;
    }

    private static Dictionary<string, char> ParseChoicePrefixes(YamlMappingNode prefixMap, Dictionary<string, IReadOnlyList<string>> intentKeywords, string source) {
        var choicePrefixes = new Dictionary<string, char>(StringComparer.Ordinal);
        foreach (var pair in SimpleYaml.GetScalarEntries(prefixMap, "choice_prefixes", source)) {
            if (pair.Value.Length != 1) {
                throw SimpleYaml.Fail(source, prefixMap, $"choice_prefixes.{pair.Key} 必须是单字符，实际 '{pair.Value}'");
            }
            if (!intentKeywords.ContainsKey(pair.Key)) {
                throw SimpleYaml.Fail(source, prefixMap, $"choice_prefixes.{pair.Key} 在 intent_keywords 中没有对应词表");
            }
            choicePrefixes[pair.Key] = pair.Value[0];
        }
        return choicePrefixes;
    }

    private static IReadOnlyList<string> ParseIntentPriority(YamlMappingNode root, Dictionary<string, IReadOnlyList<string>> intentKeywords, string source) {
        var intentPriority = SimpleYaml.GetScalarList(root, "intent_priority", source);
        if (intentPriority.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'intent_priority'");
        }
        foreach (var kind in intentPriority) {
            if (!intentKeywords.ContainsKey(kind)) {
                throw SimpleYaml.Fail(source, root, $"intent_priority 中的 '{kind}' 在 intent_keywords 中没有对应词表");
            }
        }
        foreach (var kind in intentKeywords.Keys) {
            if (!intentPriority.Contains(kind, StringComparer.Ordinal)) {
                throw SimpleYaml.Fail(source, root, $"intent_keywords.{kind} 未出现在 intent_priority 中（无法决定匹配优先级）");
            }
        }
        return intentPriority;
    }
}

/// <summary>方向确认输入判定 — 诚实模块的选项回复不属于任务，也不承接为上一轮任务的补充要求。</summary>
internal static class DToTDirectionChoice {
    /// <summary>判断输入是否为方向确认（带圈序号前缀或完整选项短语）。</summary>
    /// <param name="input">用户输入。</param>
    /// <param name="keywords">词表。</param>
    /// <returns>是方向确认时返回 <see langword="true"/>。</returns>
    public static bool IsDirectionChoice(string input, DToTKeywordCatalog keywords) {
        var text = input.Trim();
        if (text.Length == 0) {
            return false;
        }

        foreach (var prefix in keywords.DirectionChoicePrefixes) {
            if (text.StartsWith(prefix, StringComparison.Ordinal)) {
                return true;
            }
        }

        foreach (var phrase in keywords.DirectionChoicePhrases) {
            if (text.Contains(phrase, StringComparison.Ordinal)) {
                return true;
            }
        }

        return false;
    }
}

/// <summary>任务语义的确定性判定 — 命中 yml 声明的动词/代码标记即视为任务；不做 LLM 兜底。</summary>
internal static class DToTTaskSignalDetector {
    /// <summary>判断输入是否具有任务语义。</summary>
    /// <param name="input">用户输入。</param>
    /// <param name="keywords">词表。</param>
    /// <returns>是任务语义时返回 <see langword="true"/>。</returns>
    public static bool IsTask(string input, DToTKeywordCatalog keywords) {
        if (string.IsNullOrWhiteSpace(input) || input.Trim().Length < 4) {
            return false;
        }

        return keywords.TaskVerbs.Any(verb => input.Contains(verb, StringComparison.Ordinal))
            || keywords.CodeMarkers.Any(marker => input.Contains(marker, StringComparison.Ordinal));
    }
}

/// <summary>把用户对三问的回复解析为意图枚举 — 序号前缀与关键词都来自 yml。</summary>
internal static class DToTIntentParser {
    /// <summary>解析回复。</summary>
    /// <param name="answer">用户回复。</param>
    /// <param name="keywords">词表。</param>
    /// <returns>意图；无法识别返回 <see cref="IntentKind.Unknown"/>。</returns>
    public static IntentKind Parse(string answer, DToTKeywordCatalog keywords) {
        var text = answer.Trim();
        if (text.Length == 0) {
            return IntentKind.Unknown;
        }

        foreach (var pair in keywords.ChoicePrefixes) {
            if (text[0] == pair.Value) {
                return FromFactValue(pair.Key);
            }
        }

        foreach (var kind in keywords.IntentPriority) {
            if (!keywords.IntentKeywords.TryGetValue(kind, out var candidates)) {
                continue;
            }

            if (candidates.Any(candidate => text.Contains(candidate, StringComparison.OrdinalIgnoreCase))) {
                return FromFactValue(kind);
            }
        }

        return IntentKind.Unknown;
    }

    /// <summary>意图枚举 → 事实字符串（写入 <c>intent_kind</c>）。</summary>
    public static string ToFactValue(IntentKind intent) => intent switch {
        IntentKind.Purpose => "purpose",
        IntentKind.Defect => "defect",
        IntentKind.RequirementChange => "requirement_change",
        _ => "unknown",
    };

    private static IntentKind FromFactValue(string raw) => raw switch {
        "purpose" => IntentKind.Purpose,
        "defect" => IntentKind.Defect,
        "requirement_change" => IntentKind.RequirementChange,
        _ => IntentKind.Unknown,
    };
}

/// <summary>
/// 关键词提取 — 只保留「有区分度」的检索词：ASCII 标识符 + 中文滑窗，过滤 yml 声明的通用词。
/// <para>
/// 这不是语义理解，是确定性启发式：漏判的代价只是不走 D-ToT（放行旧链路），
/// 因此宁可少提取几个词，也不要让「实现」「功能」这类通用词把任意任务都判成"已实现"。
/// </para>
/// </summary>
internal static partial class DToTKeywordExtractor {
    /// <summary>
    /// 从任务描述中提取检索关键词（去重、保持出现顺序、上限取词表配置）。
    /// </summary>
    /// <param name="text">任务描述。</param>
    /// <param name="catalog">词表。</param>
    /// <returns>关键词数组；无可用词时为空数组。</returns>
    public static string[] Extract(string text, DToTKeywordCatalog catalog) {
        if (string.IsNullOrWhiteSpace(text)) {
            return [];
        }

        var generic = new HashSet<string>(catalog.GenericWords, StringComparer.Ordinal);
        var genericFileNames = new HashSet<string>(catalog.GenericFileNames, StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(catalog.MaxKeywords);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match match in AsciiTokenRegex().Matches(text)) {
            Add(match.Value);
        }

        foreach (Match match in CjkRunRegex().Matches(text)) {
            var run = match.Value;
            for (var start = 0; start + catalog.CjkGramLength <= run.Length; start++) {
                Add(run.Substring(start, catalog.CjkGramLength));
            }
        }

        return result.ToArray();

        void Add(string candidate) {
            if (result.Count >= catalog.MaxKeywords || candidate.Length < 2
                || generic.Contains(candidate) || genericFileNames.Contains(candidate)) {
                return;
            }

            if (seen.Add(candidate)) {
                result.Add(candidate);
            }
        }
    }

    [GeneratedRegex(@"[A-Za-z_][A-Za-z0-9_\.\-]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex AsciiTokenRegex();

    [GeneratedRegex(@"[\u4e00-\u9fff]+", RegexOptions.CultureInvariant)]
    private static partial Regex CjkRunRegex();
}
