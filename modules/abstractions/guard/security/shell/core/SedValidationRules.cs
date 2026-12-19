namespace JoinCode.Abstractions.Security.Shell;

/// <summary>sed 安全验证规则数据 — 严格解析 sed_validation.yml；加载失败退化为空表（全部拒绝）。</summary>
internal sealed class SedValidationRules {
    internal const string ResourceName = "JoinCode.Guard.sed_validation.yml";

    private static readonly Lazy<SedValidationRules> SharedLazy = new(LoadSafe, LazyThreadSafetyMode.ExecutionAndPublication);

    private SedValidationRules(
        FrozenSet<string> allowedCommands,
        FrozenSet<string> safePrintFlags,
        FrozenSet<string> safeSubstitutionFlags,
        FrozenSet<string> safeSubstitutionDigits,
        IReadOnlyList<string> dangerousFlagCombos,
        IReadOnlyList<string> dangerousChars,
        FrozenSet<string> dangerousSubstitutionFlags,
        string substitutionDelimiter,
        FrozenSet<string> backslashAltDelimiters,
        bool isAvailable) {
        AllowedCommands = allowedCommands;
        SafePrintFlags = safePrintFlags;
        SafeSubstitutionFlags = safeSubstitutionFlags;
        SafeSubstitutionDigits = safeSubstitutionDigits;
        DangerousFlagCombos = dangerousFlagCombos;
        DangerousChars = dangerousChars;
        DangerousSubstitutionFlags = dangerousSubstitutionFlags;
        SubstitutionDelimiter = substitutionDelimiter;
        BackslashAltDelimiters = backslashAltDelimiters;
        IsAvailable = isAvailable;
    }

    internal static SedValidationRules Default => SharedLazy.Value;
    internal bool IsAvailable { get; }
    internal FrozenSet<string> AllowedCommands { get; }
    internal FrozenSet<string> SafePrintFlags { get; }
    internal FrozenSet<string> SafeSubstitutionFlags { get; }
    internal FrozenSet<string> SafeSubstitutionDigits { get; }
    internal IReadOnlyList<string> DangerousFlagCombos { get; }
    internal IReadOnlyList<string> DangerousChars { get; }
    internal FrozenSet<string> DangerousSubstitutionFlags { get; }
    internal string SubstitutionDelimiter { get; }
    internal FrozenSet<string> BackslashAltDelimiters { get; }

    private static SedValidationRules LoadSafe() {
        try {
            var assembly = typeof(SedValidationRules).Assembly;
            using var stream = assembly.GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException($"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'");
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
        } catch {
            return Empty();
        }
    }

    private static SedValidationRules Empty() => new(
        FrozenSet<string>.Empty, FrozenSet<string>.Empty, FrozenSet<string>.Empty, FrozenSet<string>.Empty,
        [], [], FrozenSet<string>.Empty, string.Empty, FrozenSet<string>.Empty, false);

    internal static SedValidationRules Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        foreach (var key in root.Children.Keys) {
            if (key is not YamlScalarNode { Value: "version" or "allowed_commands" or "safe_print_flags" or "safe_substitution_flags" or "safe_substitution_digits" or "dangerous_flag_combos" or "dangerous_chars" or "dangerous_substitution_flags" or "substitution_delimiter" or "backslash_alt_delimiters" }) {
                throw SimpleYaml.Fail(source, root, $"未知顶层字段 '{(key as YamlScalarNode)?.Value}'");
            }
        }
        if (SimpleYaml.RequireScalar(root, "version", source) != "1") throw SimpleYaml.Fail(source, root, "version 必须为 1");
        var delimiter = SimpleYaml.RequireScalar(root, "substitution_delimiter", source);
        if (delimiter.Length != 1) throw SimpleYaml.Fail(source, root, "substitution_delimiter 必须为单字符");
        return new SedValidationRules(
            ParseSet(root, "allowed_commands", source),
            ParseSet(root, "safe_print_flags", source),
            ParseSet(root, "safe_substitution_flags", source),
            ParseSet(root, "safe_substitution_digits", source),
            ParseList(root, "dangerous_flag_combos", source),
            ParseList(root, "dangerous_chars", source),
            ParseSet(root, "dangerous_substitution_flags", source),
            delimiter,
            ParseSet(root, "backslash_alt_delimiters", source),
            true);
    }

    private static FrozenSet<string> ParseSet(YamlMappingNode root, string key, string source) {
        var list = ParseList(root, key, source);
        return list.ToFrozenSet(StringComparer.Ordinal);
    }

    private static IReadOnlyList<string> ParseList(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) throw SimpleYaml.Fail(source, root, $"'{key}' 不允许为空");
        if (values.Distinct(StringComparer.Ordinal).Count() != values.Count) throw SimpleYaml.Fail(source, root, $"'{key}' 存在重复元素");
        return values;
    }
}