namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// Bash 语义安全检查词表数据 — 从内嵌 <c>resources/guard/bash_security.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
public sealed class BashSecurityData {
    /// <summary>内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.Guard.bash_security.yml";

    private static readonly Lazy<BashSecurityData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private BashSecurityData(
        FrozenSet<string> evalLikeBuiltins,
        FrozenSet<string> zshDangerousBuiltins,
        FrozenSet<string> shellKeywords,
        FrozenDictionary<string, FrozenSet<string>> subscriptEvalFlags,
        FrozenSet<string> testArithCmpOps,
        FrozenSet<string> bareSubscriptNameBuiltins,
        FrozenSet<string> readDataFlags,
        FrozenSet<string> safeEnvVars,
        FrozenSet<string> specialVarNames,
        FrozenSet<string> structuralTypes,
        FrozenSet<string> separatorTypes,
        FrozenSet<string> declarationCommands,
        FrozenSet<string> safeWrapperCommands) {
        EvalLikeBuiltins = evalLikeBuiltins;
        ZshDangerousBuiltins = zshDangerousBuiltins;
        ShellKeywords = shellKeywords;
        SubscriptEvalFlags = subscriptEvalFlags;
        TestArithCmpOps = testArithCmpOps;
        BareSubscriptNameBuiltins = bareSubscriptNameBuiltins;
        ReadDataFlags = readDataFlags;
        SafeEnvVars = safeEnvVars;
        SpecialVarNames = specialVarNames;
        StructuralTypes = structuralTypes;
        SeparatorTypes = separatorTypes;
        DeclarationCommands = declarationCommands;
        SafeWrapperCommands = safeWrapperCommands;
    }

    /// <summary>内嵌默认数据。</summary>
    public static BashSecurityData Default => SharedLazy.Value;

    /// <summary>会执行/间接执行代码的内建命令。</summary>
    public FrozenSet<string> EvalLikeBuiltins { get; }

    /// <summary>Zsh 特有危险内建命令。</summary>
    public FrozenSet<string> ZshDangerousBuiltins { get; }

    /// <summary>Shell 关键字（非命令名）。</summary>
    public FrozenSet<string> ShellKeywords { get; }

    /// <summary>下标求值相关标志（按内建命令分组）。</summary>
    public FrozenDictionary<string, FrozenSet<string>> SubscriptEvalFlags { get; }

    /// <summary>算术比较运算符。</summary>
    public FrozenSet<string> TestArithCmpOps { get; }

    /// <summary>裸下标名称内建命令。</summary>
    public FrozenSet<string> BareSubscriptNameBuiltins { get; }

    /// <summary>read 数据标志。</summary>
    public FrozenSet<string> ReadDataFlags { get; }

    /// <summary>允许读取的环境变量。</summary>
    public FrozenSet<string> SafeEnvVars { get; }

    /// <summary>特殊变量名。</summary>
    public FrozenSet<string> SpecialVarNames { get; }

    /// <summary>结构节点类型。</summary>
    public FrozenSet<string> StructuralTypes { get; }

    /// <summary>分隔符节点类型。</summary>
    public FrozenSet<string> SeparatorTypes { get; }

    /// <summary>声明类命令。</summary>
    public FrozenSet<string> DeclarationCommands { get; }

    /// <summary>安全包装命令（仅修饰后续命令）。</summary>
    public FrozenSet<string> SafeWrapperCommands { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    public static BashSecurityData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new BashSecurityData(
            ParseSet(root, "eval_like_builtins", source, StringComparer.OrdinalIgnoreCase),
            ParseSet(root, "zsh_dangerous_builtins", source, StringComparer.OrdinalIgnoreCase),
            ParseSet(root, "shell_keywords", source, StringComparer.OrdinalIgnoreCase),
            ParseSubscriptEvalFlags(root, source),
            ParseSet(root, "test_arith_cmp_ops", source, StringComparer.Ordinal),
            ParseSet(root, "bare_subscript_name_builtins", source, StringComparer.OrdinalIgnoreCase),
            ParseSet(root, "read_data_flags", source, StringComparer.Ordinal),
            ParseSet(root, "safe_env_vars", source, StringComparer.OrdinalIgnoreCase),
            ParseSet(root, "special_var_names", source, StringComparer.Ordinal),
            ParseSet(root, "structural_types", source, StringComparer.Ordinal),
            ParseSet(root, "separator_types", source, StringComparer.Ordinal, allowWhitespaceScalars: true),
            ParseSet(root, "declaration_commands", source, StringComparer.OrdinalIgnoreCase),
            ParseSet(root, "safe_wrapper_commands", source, StringComparer.OrdinalIgnoreCase));
    }

    private static FrozenSet<string> ParseSet(
        YamlMappingNode root, string key, string source, StringComparer comparer,
        bool allowWhitespaceScalars = false) {
        var sequence = SimpleYaml.TryGetSequence(root, key, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'");

        var seen = new HashSet<string>(comparer);
        foreach (var child in sequence.Children) {
            if (child is not YamlScalarNode scalar || scalar.Value is null) {
                throw SimpleYaml.Fail(source, child, $"'{key}' 的元素必须是非空标量");
            }
            if (string.IsNullOrWhiteSpace(scalar.Value) && !allowWhitespaceScalars) {
                throw SimpleYaml.Fail(source, child, $"'{key}' 的元素必须是非空标量");
            }
            if (!seen.Add(scalar.Value)) {
                throw SimpleYaml.Fail(source, child, $"'{key}' 元素 '{scalar.Value}' 重复");
            }
        }

        if (seen.Count == 0) {
            throw SimpleYaml.Fail(source, sequence, $"'{key}' 不能为空");
        }
        return seen.ToFrozenSet(comparer);
    }

    private static FrozenDictionary<string, FrozenSet<string>> ParseSubscriptEvalFlags(
        YamlMappingNode root, string source) {
        const string key = "subscript_eval_flags";
        var map = SimpleYaml.TryGetMapping(root, key, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'");

        var entries = new Dictionary<string, FrozenSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode keyScalar || string.IsNullOrWhiteSpace(keyScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, $"'{key}' 的命令名必须是非空标量");
            }
            if (pair.Value is not YamlSequenceNode flagSequence) {
                throw SimpleYaml.Fail(source, pair.Value, $"'{key}.{keyScalar.Value}' 必须是序列");
            }

            var flags = new HashSet<string>(StringComparer.Ordinal);
            foreach (var flagNode in flagSequence.Children) {
                if (flagNode is not YamlScalarNode flagScalar || string.IsNullOrWhiteSpace(flagScalar.Value)) {
                    throw SimpleYaml.Fail(source, flagNode, $"'{key}.{keyScalar.Value}' 的标志必须是非空标量");
                }
                if (!flags.Add(flagScalar.Value)) {
                    throw SimpleYaml.Fail(source, flagNode, $"'{key}.{keyScalar.Value}' 标志 '{flagScalar.Value}' 重复");
                }
            }

            if (flags.Count == 0) {
                throw SimpleYaml.Fail(source, flagSequence, $"'{key}.{keyScalar.Value}' 不能为空");
            }
            if (!entries.TryAdd(keyScalar.Value, flags.ToFrozenSet(StringComparer.Ordinal))) {
                throw SimpleYaml.Fail(source, pair.Key, $"'{key}' 命令 '{keyScalar.Value}' 重复");
            }
        }

        if (entries.Count == 0) {
            throw SimpleYaml.Fail(source, map, $"'{key}' 不能为空");
        }
        return entries.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static BashSecurityData Load() {
        var assembly = typeof(BashSecurityData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Abstractions.Guard.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
