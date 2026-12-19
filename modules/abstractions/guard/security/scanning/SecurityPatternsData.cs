namespace JoinCode.Abstractions.Security.Scanning;

/// <summary>
/// 密钥/敏感文件扫描规则数据 — 从内嵌 <c>resources/guard/security_patterns.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
public sealed class SecurityPatternsData {
    /// <summary>内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.Guard.security_patterns.yml";

    private static readonly Lazy<SecurityPatternsData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private SecurityPatternsData(
        FrozenDictionary<SensitiveFilePattern, string[]> sensitiveFilePatternsByCategory,
        FrozenSet<string> sensitivePathSegments,
        GitleaksRule[] gitleaksRules,
        string[] secretPrefixes,
        FrozenDictionary<string, string> ruleIdLabels,
        string[] legacySecretRegexPatterns,
        WindowsPathRule[] windowsPathRules) {
        SensitiveFilePatternsByCategory = sensitiveFilePatternsByCategory;
        SensitivePathSegments = sensitivePathSegments;
        GitleaksRules = gitleaksRules;
        SecretPrefixes = secretPrefixes;
        RuleIdLabels = ruleIdLabels;
        LegacySecretRegexPatterns = legacySecretRegexPatterns;
        WindowsPathRules = windowsPathRules;
    }

    /// <summary>内嵌默认数据。</summary>
    public static SecurityPatternsData Default => SharedLazy.Value;

    /// <summary>敏感文件模式按枚举分类（不含委托 <see cref="VcsDirectoryExclusions"/> 的 VcsInternal）。</summary>
    public FrozenDictionary<SensitiveFilePattern, string[]> SensitiveFilePatternsByCategory { get; }

    /// <summary>敏感路径段集合（大小写不敏感）。</summary>
    public FrozenSet<string> SensitivePathSegments { get; }

    /// <summary>高置信度 gitleaks 规则（保持 yml 声明顺序）。</summary>
    public GitleaksRule[] GitleaksRules { get; }

    /// <summary>密钥前缀快速预筛子串（保持声明顺序）。</summary>
    public string[] SecretPrefixes { get; }

    /// <summary>规则 ID 片段到人类可读标签的映射（大小写不敏感）。</summary>
    public FrozenDictionary<string, string> RuleIdLabels { get; }

    /// <summary>旧版密钥检测正则模式（GitSecretScanner 使用）。</summary>
    public string[] LegacySecretRegexPatterns { get; }

    /// <summary>Windows 可疑路径规则（保持 yml 声明顺序 = 匹配优先级）。</summary>
    public WindowsPathRule[] WindowsPathRules { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    public static SecurityPatternsData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new SecurityPatternsData(
            ParseCategories(root, source),
            ParseRequiredStringSet(root, "sensitive_path_segments", source),
            ParseGitleaksRules(root, source),
            ParseRequiredStringList(root, "secret_prefixes", source, StringComparer.Ordinal),
            ParseLabels(root, source),
            ParseLegacyRegexes(root, source),
            ParseWindowsPathRules(root, source));
    }

    private static FrozenDictionary<SensitiveFilePattern, string[]> ParseCategories(
        YamlMappingNode root, string source) {
        var map = SimpleYaml.TryGetMapping(root, "sensitive_file_patterns", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'sensitive_file_patterns'（不允许为空）");
        if (map.Children.Count == 0) {
            throw SimpleYaml.Fail(source, map, "缺少必填字段 'sensitive_file_patterns'（不允许为空）");
        }

        var categories = new Dictionary<SensitiveFilePattern, string[]>();
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode keyScalar || string.IsNullOrWhiteSpace(keyScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, "'sensitive_file_patterns' 的分类名必须是非空标量");
            }
            var category = SensitiveFilePatternExtensions.FromValue(keyScalar.Value)
                ?? throw SimpleYaml.Fail(source, pair.Key,
                    $"'sensitive_file_patterns' 的分类 '{keyScalar.Value}' 不是合法的 SensitiveFilePattern 枚举值");
            if (pair.Value is not YamlSequenceNode sequence || sequence.Children.Count == 0) {
                throw SimpleYaml.Fail(source, pair.Value, $"sensitive_file_patterns.{keyScalar.Value} 必须是非空序列");
            }

            var patterns = new List<string>(sequence.Children.Count);
            foreach (var child in sequence.Children) {
                if (child is not YamlScalarNode valueScalar || string.IsNullOrWhiteSpace(valueScalar.Value)) {
                    throw SimpleYaml.Fail(source, child, $"sensitive_file_patterns.{keyScalar.Value} 的元素必须是非空标量");
                }
                patterns.Add(valueScalar.Value);
            }
            if (!categories.TryAdd(category, [.. patterns])) {
                throw SimpleYaml.Fail(source, pair.Key, $"'sensitive_file_patterns' 分类 '{keyScalar.Value}' 重复");
            }
        }
        return categories.ToFrozenDictionary();
    }

    private static FrozenSet<string> ParseRequiredStringSet(YamlMappingNode root, string key, string source) {
        var values = ParseRequiredStringList(root, key, source, StringComparer.OrdinalIgnoreCase);
        return values.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string[] ParseRequiredStringList(
        YamlMappingNode root, string key, string source, IEqualityComparer<string> comparer) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }

        var seen = new HashSet<string>(comparer);
        foreach (var value in values) {
            if (!seen.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素 '{value}' 重复");
            }
        }
        return [.. values];
    }

    private static GitleaksRule[] ParseGitleaksRules(YamlMappingNode root, string source) {
        var sequence = SimpleYaml.TryGetSequence(root, "gitleaks_rules", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'gitleaks_rules'（不允许为空）");
        if (sequence.Children.Count == 0) {
            throw SimpleYaml.Fail(source, sequence, "缺少必填字段 'gitleaks_rules'（不允许为空）");
        }

        var rules = new List<GitleaksRule>(sequence.Children.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var child in sequence.Children) {
            if (child is not YamlMappingNode ruleMap) {
                throw SimpleYaml.Fail(source, child, "'gitleaks_rules' 的元素必须是映射");
            }
            var id = SimpleYaml.RequireScalar(ruleMap, "id", source);
            var pattern = SimpleYaml.RequireScalar(ruleMap, "pattern", source);
            var flags = SimpleYaml.TryGetScalar(ruleMap, "flags");
            if (flags is not (null or "" or "i")) {
                throw SimpleYaml.Fail(source, ruleMap, $"gitleaks_rules.{id}.flags 只允许 'i' 或 null，实际为 '{flags}'");
            }
            if (!ids.Add(id)) {
                throw SimpleYaml.Fail(source, ruleMap, $"gitleaks_rules 规则 ID '{id}' 重复");
            }
            ValidateRegex(pattern, source, ruleMap, $"gitleaks_rules.{id}.pattern");
            rules.Add(new GitleaksRule(id, pattern, string.IsNullOrEmpty(flags) ? null : flags));
        }
        return [.. rules];
    }

    private static FrozenDictionary<string, string> ParseLabels(YamlMappingNode root, string source) {
        var map = SimpleYaml.TryGetMapping(root, "rule_id_labels", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'rule_id_labels'（不允许为空）");
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode keyScalar || string.IsNullOrWhiteSpace(keyScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, "'rule_id_labels' 的键必须是非空标量");
            }
            if (pair.Value is not YamlScalarNode valueScalar || string.IsNullOrWhiteSpace(valueScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Value, $"rule_id_labels.{keyScalar.Value} 必须是非空标量");
            }
            if (!labels.TryAdd(keyScalar.Value, valueScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, $"'rule_id_labels' 键 '{keyScalar.Value}' 重复");
            }
        }
        if (labels.Count == 0) {
            throw SimpleYaml.Fail(source, map, "缺少必填字段 'rule_id_labels'（不允许为空）");
        }
        return labels.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static string[] ParseLegacyRegexes(YamlMappingNode root, string source) {
        var patterns = ParseRequiredStringList(root, "legacy_secret_regexes", source, StringComparer.Ordinal);
        foreach (var pattern in patterns) {
            ValidateRegex(pattern, source, root, "legacy_secret_regexes");
        }
        return patterns;
    }

    private static WindowsPathRule[] ParseWindowsPathRules(YamlMappingNode root, string source) {
        var sequence = SimpleYaml.TryGetSequence(root, "windows_path_rules", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'windows_path_rules'（不允许为空）");
        if (sequence.Children.Count == 0) {
            throw SimpleYaml.Fail(source, sequence, "缺少必填字段 'windows_path_rules'（不允许为空）");
        }

        var rules = new List<WindowsPathRule>(sequence.Children.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var child in sequence.Children) {
            if (child is not YamlMappingNode ruleMap) {
                throw SimpleYaml.Fail(source, child, "'windows_path_rules' 的元素必须是映射");
            }
            var id = SimpleYaml.RequireScalar(ruleMap, "id", source);
            if (!ids.Add(id)) {
                throw SimpleYaml.Fail(source, ruleMap, $"windows_path_rules 规则 ID '{id}' 重复");
            }
            var kindValue = SimpleYaml.RequireScalar(ruleMap, "kind", source);
            var kind = WindowsPathRuleKindExtensions.FromValue(kindValue)
                ?? throw SimpleYaml.Fail(source, ruleMap, $"windows_path_rules.{id}.kind 未知: '{kindValue}'");
            rules.Add(ParseWindowsPathRule(ruleMap, source, id, kind));
        }
        return [.. rules];
    }

    private static WindowsPathRule ParseWindowsPathRule(YamlMappingNode ruleMap, string source, string id, WindowsPathRuleKind kind) {
        switch (kind) {
            case WindowsPathRuleKind.ColonAfterDrive: {
                EnsureRuleKeys(ruleMap, ["id", "kind", "min_prefix"], source, id);
                var minPrefix = SimpleYaml.TryGetInt(ruleMap, "min_prefix", source)
                    ?? throw SimpleYaml.Fail(source, ruleMap, $"windows_path_rules.{id}.min_prefix 必填");
                if (minPrefix < 0) {
                    throw SimpleYaml.Fail(source, ruleMap, $"windows_path_rules.{id}.min_prefix 不能为负数");
                }
                return new WindowsPathRule(id, kind, minPrefix, null, []);
            }
            case WindowsPathRuleKind.Regex: {
                EnsureRuleKeys(ruleMap, ["id", "kind", "pattern"], source, id);
                var pattern = SimpleYaml.RequireScalar(ruleMap, "pattern", source);
                ValidateRegex(pattern, source, ruleMap, $"windows_path_rules.{id}.pattern");
                return new WindowsPathRule(id, kind, 0, pattern, []);
            }
            case WindowsPathRuleKind.Prefixes: {
                EnsureRuleKeys(ruleMap, ["id", "kind", "prefixes"], source, id);
                var prefixes = SimpleYaml.GetScalarList(ruleMap, "prefixes", source);
                if (prefixes.Count == 0) {
                    throw SimpleYaml.Fail(source, ruleMap, $"windows_path_rules.{id}.prefixes 不能为空");
                }
                if (prefixes.Distinct(StringComparer.Ordinal).Count() != prefixes.Count) {
                    throw SimpleYaml.Fail(source, ruleMap, $"windows_path_rules.{id}.prefixes 存在重复项");
                }
                return new WindowsPathRule(id, kind, 0, null, [.. prefixes]);
            }
            case WindowsPathRuleKind.DosDeviceName: {
                EnsureRuleKeys(ruleMap, ["id", "kind"], source, id);
                return new WindowsPathRule(id, kind, 0, null, []);
            }
            default:
                throw SimpleYaml.Fail(source, ruleMap, $"windows_path_rules.{id}.kind 未知: '{kind.ToValue()}'");
        }
    }

    private static void EnsureRuleKeys(YamlMappingNode ruleMap, IReadOnlyList<string> allowed, string source, string id) {
        foreach (var key in ruleMap.Children.Keys) {
            if (key is not YamlScalarNode scalar || scalar.Value is null || !allowed.Contains(scalar.Value, StringComparer.Ordinal)) {
                throw SimpleYaml.Fail(source, ruleMap, $"windows_path_rules.{id} 包含未知字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
    }

    private static void ValidateRegex(string pattern, string source, YamlNode node, string field) {
        try {
            _ = new Regex(pattern, RegexOptions.None, FeatureFlagCatalog.GetTimeSpan("SecurityPatternsData.RegexTimeoutMs"));
        } catch (ArgumentException ex) {
            throw SimpleYaml.Fail(source, node, $"{field} 不是合法正则：{ex.Message}");
        }
    }

    private static SecurityPatternsData Load() {
        var assembly = typeof(SecurityPatternsData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Abstractions.Guard.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
