namespace Core.Security.DangerClassification;

/// <summary>
/// 危险规则数据 — 从内嵌 <c>resources/guard/danger_rules.yml</c> 读取参数 / 组合 / 字符串模式 / 危险路径 / 风险等级映射。
/// <para>
/// 规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。
/// 任一张表为空、重复键、未知枚举、组合模式非小写都在启动时直接失败 —— 少一张表等于关掉一层防护。
/// </para>
/// </summary>
public sealed class DangerRuleData {
    /// <summary>内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.Guard.danger_rules.yml";

    /// <summary>参数作用域标记：只对「删除 / 写类命令」生效，命令集合由 <see cref="DangerousCommandCatalog.Commands"/> 风险类型派生。</summary>
    public const string DestructiveScope = "destructive";

    private const string FlagsKey = "flags";
    private const string CombinationsKey = "combinations";
    private const string PatternsKey = "dangerous_patterns";
    private const string PathsKey = "dangerous_paths";
    private const string RiskToLevelKey = "risk_to_level";
    private const string InterpreterCommandsKey = "interpreter_commands";
    private const string CommandExecutorCommandsKey = "command_executor_commands";
    private const string CommandWrapperCommandsKey = "command_wrapper_commands";
    private const string InlineExecFlagsKey = "inline_exec_flags";
    private const string RiskPriorityKey = "risk_priority";
    private const string Win32PrefixesKey = "win32_long_path_prefixes";
    private const string DeletionHeuristicKey = "deletion_heuristic";
    private const string GitRulesKey = "git_rules";

    private static readonly Lazy<DangerRuleData> SharedLazy =
        new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private DangerRuleData(
        IReadOnlyList<FlagSpec> flags,
        IReadOnlyList<DangerousCommandCatalog.CombinationEntry> combinations,
        DangerousCommandCatalog.DangerousPatternEntry[] dangerousPatterns,
        FrozenDictionary<string, CommandDangerLevel> dangerousPaths,
        FrozenDictionary<CommandRisk, CommandDangerLevel> riskToLevel,
        FrozenSet<string> interpreterCommands,
        FrozenSet<string> commandExecutorCommands,
        FrozenSet<string> commandWrapperCommands,
        FrozenSet<string> inlineExecFlags,
        CommandRisk[] riskPriority,
        IReadOnlyList<string> win32LongPathPrefixes,
        DeletionHeuristicConfig deletionHeuristic,
        GitRulesConfig gitRules) {
        Flags = flags;
        Combinations = combinations;
        DangerousPatterns = dangerousPatterns;
        DangerousPaths = dangerousPaths;
        RiskToLevel = riskToLevel;
        InterpreterCommands = interpreterCommands;
        CommandExecutorCommands = commandExecutorCommands;
        CommandWrapperCommands = commandWrapperCommands;
        InlineExecFlags = inlineExecFlags;
        RiskPriority = riskPriority;
        Win32LongPathPrefixes = win32LongPathPrefixes;
        DeletionHeuristic = deletionHeuristic;
        GitRules = gitRules;
    }

    /// <summary>内嵌默认数据。</summary>
    public static DangerRuleData Default => SharedLazy.Value;

    /// <summary>危险参数（保持声明顺序）。</summary>
    public IReadOnlyList<FlagSpec> Flags { get; }

    /// <summary>危险组合（保持声明顺序，匹配结果与顺序无关）。</summary>
    public IReadOnlyList<DangerousCommandCatalog.CombinationEntry> Combinations { get; }

    /// <summary>危险命令字符串模式。</summary>
    public DangerousCommandCatalog.DangerousPatternEntry[] DangerousPatterns { get; }

    /// <summary>危险路径 → 等级（大小写不敏感）。</summary>
    public FrozenDictionary<string, CommandDangerLevel> DangerousPaths { get; }

    /// <summary>风险类型 → 默认危险等级。</summary>
    public FrozenDictionary<CommandRisk, CommandDangerLevel> RiskToLevel { get; }

    /// <summary>解释器命令（大小写不敏感）。</summary>
    public FrozenSet<string> InterpreterCommands { get; }

    /// <summary>转发器命令（参数本身是一条命令）。</summary>
    public FrozenSet<string> CommandExecutorCommands { get; }

    /// <summary>命令包装器（不改语义，只加权限 / 环境 / 计时）。</summary>
    public FrozenSet<string> CommandWrapperCommands { get; }

    /// <summary>参数中内嵌命令的标志。</summary>
    public FrozenSet<string> InlineExecFlags { get; }

    /// <summary>风险类型优先级（从高到低），用于多风险取主风险。</summary>
    public CommandRisk[] RiskPriority { get; }

    /// <summary>Win32 长路径前缀（绕过 Win32 解析）。</summary>
    public IReadOnlyList<string> Win32LongPathPrefixes { get; }

    /// <summary>删除命令递归 + 强制组合启发式数据。</summary>
    public DeletionHeuristicConfig DeletionHeuristic { get; }

    /// <summary>Git 条件只读与不可撤回语义规则。</summary>
    public GitRulesConfig GitRules { get; }

    /// <summary>删除启发式配置。</summary>
    public sealed record DeletionHeuristicConfig(
        FrozenSet<string> RecurseFlags,
        FrozenSet<string> ForceFlags,
        string ShortFlagPrefix,
        FrozenSet<string> ShortRecurseChars,
        FrozenSet<string> ShortForceChars,
        FrozenSet<string> RootTargets);

    /// <summary>Git 条件只读规则（deny_flags / allow_second / allow_flags 三选一）。</summary>
    public sealed record GitConditionalReadOnlyRule(
        string Subcommand,
        IReadOnlyList<string> DenyFlags,
        IReadOnlyList<string> AllowSecond,
        IReadOnlyList<string> AllowFlags);

    /// <summary>Git 不可撤回规则。</summary>
    public sealed record GitIrreversibleConfig(
        FrozenSet<string> UnconditionalSubcommands,
        FrozenDictionary<string, FrozenSet<string>> SecondPosition,
        FrozenDictionary<string, FrozenSet<string>> DeleteFlagSubcommands);

    /// <summary>Git 规则配置。</summary>
    public sealed record GitRulesConfig(
        string Command,
        bool NoArgsReadOnly,
        IReadOnlyList<GitConditionalReadOnlyRule> ConditionalReadOnly,
        GitIrreversibleConfig Irreversible);

    /// <summary>
    /// 危险参数规格 — <see cref="AppliesToDestructive"/> 为 <see langword="true"/> 时，
    /// 由目录按「删除 / 写类命令」集合展开为具体命令作用域。
    /// </summary>
    /// <param name="Flag">参数原文。</param>
    /// <param name="RiskType">风险类型。</param>
    /// <param name="Level">危险等级。</param>
    /// <param name="Description">说明。</param>
    /// <param name="AppliesToDestructive">是否只对删除 / 写类命令生效。</param>
    public sealed record FlagSpec(
        string Flag,
        CommandRisk RiskType,
        CommandDangerLevel Level,
        string Description,
        bool AppliesToDestructive);

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    public static DangerRuleData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new DangerRuleData(
            ParseFlags(root, source),
            ParseCombinations(root, source),
            ParseDangerousPatterns(root, source),
            ParseDangerousPaths(root, source),
            ParseRiskToLevel(root, source),
            ParseCommandSet(root, InterpreterCommandsKey, source),
            ParseCommandSet(root, CommandExecutorCommandsKey, source),
            ParseCommandSet(root, CommandWrapperCommandsKey, source),
            ParseCommandSet(root, InlineExecFlagsKey, source),
            ParseRiskPriority(root, source),
            ParseStringList(root, Win32PrefixesKey, source),
            ParseDeletionHeuristic(root, source),
            ParseGitRules(root, source));
    }

    private static FlagSpec[] ParseFlags(YamlMappingNode root, string source) {
        var sequence = RequireSequence(root, FlagsKey, source);
        var result = new List<FlagSpec>(sequence.Children.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var child in sequence.Children) {
            index++;
            if (child is not YamlMappingNode map) {
                throw SimpleYaml.Fail(source, child, $"'{FlagsKey}' 第 {index} 个元素必须是映射");
            }

            var flag = SimpleYaml.RequireScalar(map, "flag", source);
            var description = SimpleYaml.RequireScalar(map, "description", source);
            var risk = DangerYaml.ParseEnum<CommandRisk>(
                SimpleYaml.RequireScalar(map, "risk", source), "risk", source, map);
            var level = DangerYaml.ParseEnum<CommandDangerLevel>(
                SimpleYaml.RequireScalar(map, "level", source), "level", source, map);
            var destructive = false;
            if (TryGetChild(map, "applies_to") is { } appliesNode) {
                if (appliesNode is not YamlScalarNode appliesScalar ||
                    !string.Equals(appliesScalar.Value, DestructiveScope, StringComparison.OrdinalIgnoreCase)) {
                    throw SimpleYaml.Fail(source, appliesNode,
                        $"字段 'applies_to' 取值非法：只支持 '{DestructiveScope}'，省略表示对所有命令生效");
                }
                destructive = true;
            }

            if (!seen.Add(flag)) {
                throw SimpleYaml.Fail(source, map, $"参数 '{flag}' 重复");
            }
            result.Add(new FlagSpec(flag, risk, level, description, destructive));
        }

        if (result.Count == 0) {
            throw SimpleYaml.Fail(source, sequence, $"'{FlagsKey}' 不能为空");
        }
        return [.. result];
    }

    private static DangerousCommandCatalog.CombinationEntry[] ParseCombinations(YamlMappingNode root, string source) {
        var sequence = RequireSequence(root, CombinationsKey, source);
        var result = new List<DangerousCommandCatalog.CombinationEntry>(sequence.Children.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var child in sequence.Children) {
            index++;
            if (child is not YamlMappingNode map) {
                throw SimpleYaml.Fail(source, child, $"'{CombinationsKey}' 第 {index} 个元素必须是映射");
            }

            var patterns = SimpleYaml.GetScalarList(map, "patterns", source);
            if (patterns.Count == 0) {
                throw SimpleYaml.Fail(source, map, $"第 {index} 个组合缺少必填字段 'patterns'（至少一个模式）");
            }
            foreach (var pattern in patterns) {
                if (!string.Equals(pattern, pattern.ToLowerInvariant(), StringComparison.Ordinal)) {
                    throw SimpleYaml.Fail(source, map, $"组合模式 '{pattern}' 必须小写（匹配时按小写比对）");
                }
            }

            var description = SimpleYaml.RequireScalar(map, "description", source);
            var risk = DangerYaml.ParseEnum<CommandRisk>(
                SimpleYaml.RequireScalar(map, "risk", source), "risk", source, map);
            var level = DangerYaml.ParseEnum<CommandDangerLevel>(
                SimpleYaml.RequireScalar(map, "level", source), "level", source, map);

            if (!seen.Add(string.Join('\u0001', patterns))) {
                throw SimpleYaml.Fail(source, map, $"组合 [{string.Join(", ", patterns)}] 重复");
            }
            result.Add(new DangerousCommandCatalog.CombinationEntry([.. patterns], risk, level, description));
        }

        if (result.Count == 0) {
            throw SimpleYaml.Fail(source, sequence, $"'{CombinationsKey}' 不能为空");
        }
        return [.. result];
    }

    private static DangerousCommandCatalog.DangerousPatternEntry[] ParseDangerousPatterns(
        YamlMappingNode root, string source) {
        var sequence = RequireSequence(root, PatternsKey, source);
        var result = new List<DangerousCommandCatalog.DangerousPatternEntry>(sequence.Children.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var child in sequence.Children) {
            index++;
            if (child is not YamlMappingNode map) {
                throw SimpleYaml.Fail(source, child, $"'{PatternsKey}' 第 {index} 个元素必须是映射");
            }

            var pattern = SimpleYaml.RequireScalar(map, "pattern", source);
            var description = SimpleYaml.RequireScalar(map, "description", source);
            if (!seen.Add(pattern)) {
                throw SimpleYaml.Fail(source, map, $"模式 '{pattern}' 重复");
            }
            result.Add(new DangerousCommandCatalog.DangerousPatternEntry(pattern, description));
        }

        if (result.Count == 0) {
            throw SimpleYaml.Fail(source, sequence, $"'{PatternsKey}' 不能为空");
        }
        return [.. result];
    }

    private static FrozenDictionary<string, CommandDangerLevel> ParseDangerousPaths(
        YamlMappingNode root, string source) {
        var map = SimpleYaml.TryGetMapping(root, PathsKey, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{PathsKey}'");

        var entries = new Dictionary<string, CommandDangerLevel>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, value) in SimpleYaml.GetScalarEntries(map, PathsKey, source)) {
            var level = DangerYaml.ParseEnum<CommandDangerLevel>(value, PathsKey + "." + path, source, map);
            if (!entries.TryAdd(path, level)) {
                throw SimpleYaml.Fail(source, map, $"危险路径 '{path}' 重复");
            }
        }

        if (entries.Count == 0) {
            throw SimpleYaml.Fail(source, map, $"'{PathsKey}' 不能为空");
        }
        return entries.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static FrozenDictionary<CommandRisk, CommandDangerLevel> ParseRiskToLevel(
        YamlMappingNode root, string source) {
        var map = SimpleYaml.TryGetMapping(root, RiskToLevelKey, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{RiskToLevelKey}'");

        var entries = new Dictionary<CommandRisk, CommandDangerLevel>();
        foreach (var (riskName, levelName) in SimpleYaml.GetScalarEntries(map, RiskToLevelKey, source)) {
            var risk = DangerYaml.ParseEnum<CommandRisk>(riskName, RiskToLevelKey, source, map);
            var level = DangerYaml.ParseEnum<CommandDangerLevel>(levelName, RiskToLevelKey, source, map);
            if (!entries.TryAdd(risk, level)) {
                throw SimpleYaml.Fail(source, map, $"风险类型 '{riskName}' 重复");
            }
        }

        if (entries.Count == 0) {
            throw SimpleYaml.Fail(source, map, $"'{RiskToLevelKey}' 不能为空");
        }
        return entries.ToFrozenDictionary();
    }

    private static FrozenSet<string> ParseCommandSet(YamlMappingNode root, string key, string source) {
        var sequence = RequireSequence(root, key, source);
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

    private static CommandRisk[] ParseRiskPriority(YamlMappingNode root, string source) {
        var sequence = RequireSequence(root, RiskPriorityKey, source);
        var result = new List<CommandRisk>(sequence.Children.Count);
        var seen = new HashSet<CommandRisk>();
        foreach (var child in sequence.Children) {
            if (child is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value)) {
                throw SimpleYaml.Fail(source, child, $"'{RiskPriorityKey}' 的元素必须是非空标量");
            }

            var risk = DangerYaml.ParseEnum<CommandRisk>(scalar.Value, RiskPriorityKey, source, child);
            if (risk == CommandRisk.None) {
                throw SimpleYaml.Fail(source, child, $"'{RiskPriorityKey}' 不能包含 'none'（无风险不参与优先级比较）");
            }
            if (!seen.Add(risk)) {
                throw SimpleYaml.Fail(source, child, $"'{RiskPriorityKey}' 元素 '{scalar.Value}' 重复");
            }
            result.Add(risk);
        }

        if (result.Count == 0) {
            throw SimpleYaml.Fail(source, sequence, $"'{RiskPriorityKey}' 不能为空");
        }
        return [.. result];
    }

    private static IReadOnlyList<string> ParseStringList(YamlMappingNode root, string key, string source) {
        var sequence = RequireSequence(root, key, source);
        var result = new List<string>(sequence.Children.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var child in sequence.Children) {
            if (child is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value)) {
                throw SimpleYaml.Fail(source, child, $"'{key}' 的元素必须是非空标量");
            }
            if (!seen.Add(scalar.Value)) {
                throw SimpleYaml.Fail(source, child, $"'{key}' 元素 '{scalar.Value}' 重复");
            }
            result.Add(scalar.Value);
        }
        if (result.Count == 0) throw SimpleYaml.Fail(source, sequence, $"'{key}' 不能为空");
        return result;
    }

    private static FrozenSet<string> ParseStringSetNode(YamlMappingNode map, string key, string source) =>
        ParseStringList(map, key, source).ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static DeletionHeuristicConfig ParseDeletionHeuristic(YamlMappingNode root, string source) {
        var map = SimpleYaml.TryGetMapping(root, DeletionHeuristicKey, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{DeletionHeuristicKey}'");
        var prefix = SimpleYaml.RequireScalar(map, "short_flag_prefix", source);
        if (prefix.Length == 0) throw SimpleYaml.Fail(source, map, "'short_flag_prefix' 不能为空");
        return new DeletionHeuristicConfig(
            ParseStringSetNode(map, "recurse_flags", source),
            ParseStringSetNode(map, "force_flags", source),
            prefix,
            ParseStringSetNode(map, "short_recurse_chars", source),
            ParseStringSetNode(map, "short_force_chars", source),
            ParseStringSetNode(map, "root_targets", source));
    }

    private static GitRulesConfig ParseGitRules(YamlMappingNode root, string source) {
        var map = SimpleYaml.TryGetMapping(root, GitRulesKey, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{GitRulesKey}'");
        var command = SimpleYaml.RequireScalar(map, "command", source);
        var noArgs = SimpleYaml.RequireScalar(map, "no_args_read_only", source);
        if (noArgs is not ("true" or "false")) throw SimpleYaml.Fail(source, map, "'no_args_read_only' 必须为 true/false");
        return new GitRulesConfig(
            command,
            string.Equals(noArgs, "true", StringComparison.Ordinal),
            ParseGitConditionalReadOnly(map, source),
            ParseGitIrreversible(map, source));
    }

    private static GitConditionalReadOnlyRule[] ParseGitConditionalReadOnly(YamlMappingNode map, string source) {
        var sequence = RequireSequence(map, "conditional_read_only", source);
        var result = new List<GitConditionalReadOnlyRule>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in sequence.Children) {
            if (child is not YamlMappingNode item) throw SimpleYaml.Fail(source, child, "'conditional_read_only' 元素必须是映射");
            var subcommand = SimpleYaml.RequireScalar(item, "subcommand", source);
            var deny = TryGetList(item, "deny_flags", source);
            var second = TryGetList(item, "allow_second", source);
            var flags = TryGetList(item, "allow_flags", source);
            var modes = (deny.Count > 0 ? 1 : 0) + (second.Count > 0 ? 1 : 0) + (flags.Count > 0 ? 1 : 0);
            if (modes != 1) throw SimpleYaml.Fail(source, item, "deny_flags / allow_second / allow_flags 必须且只能填一组");
            if (!seen.Add(subcommand)) throw SimpleYaml.Fail(source, item, $"条件只读子命令 '{subcommand}' 重复");
            result.Add(new GitConditionalReadOnlyRule(subcommand, deny, second, flags));
        }
        if (result.Count == 0) throw SimpleYaml.Fail(source, sequence, "'conditional_read_only' 不能为空");
        return [.. result];
    }

    private static IReadOnlyList<string> TryGetList(YamlMappingNode map, string key, string source) =>
        TryGetChild(map, key) is null ? [] : ParseStringList(map, key, source);

    private static GitIrreversibleConfig ParseGitIrreversible(YamlMappingNode map, string source) {
        var irrev = SimpleYaml.TryGetMapping(map, "irreversible", source)
            ?? throw SimpleYaml.Fail(source, map, "缺少必填字段 'irreversible'");
        var unconditional = ParseStringSetNode(irrev, "unconditional_subcommands", source);
        var second = ParseStringSetMap(irrev, "second_position", source);
        var flags = ParseStringSetMap(irrev, "delete_flag_subcommands", source);
        return new GitIrreversibleConfig(unconditional, second, flags);
    }

    private static FrozenDictionary<string, FrozenSet<string>> ParseStringSetMap(
        YamlMappingNode root, string key, string source) {
        var map = SimpleYaml.TryGetMapping(root, key, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'");
        var entries = new Dictionary<string, FrozenSet<string>>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (subcommand, value) in map.Children) {
            if (subcommand is not YamlScalarNode { Value: { Length: > 0 } name } || !seen.Add(name)) {
                throw SimpleYaml.Fail(source, subcommand, $"'{key}' 子命令名非法或重复");
            }
            if (value is not YamlSequenceNode seq || seq.Children.Count == 0) {
                throw SimpleYaml.Fail(source, value, $"'{key}.{name}' 必须是非空序列");
            }
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var child in seq.Children) {
                if (child is not YamlScalarNode { Value: { Length: > 0 } item } || !set.Add(item)) {
                    throw SimpleYaml.Fail(source, child, $"'{key}.{name}' 包含非法或重复元素");
                }
            }
            entries[name] = set.ToFrozenSet(StringComparer.Ordinal);
        }
        if (entries.Count == 0) throw SimpleYaml.Fail(source, map, $"'{key}' 不能为空");
        return entries.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static YamlSequenceNode RequireSequence(YamlMappingNode root, string key, string source) =>
        SimpleYaml.TryGetSequence(root, key, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'");

    private static YamlNode? TryGetChild(YamlMappingNode map, string key) {
        foreach (var pair in map.Children) {
            if (pair.Key is YamlScalarNode scalar &&
                string.Equals(scalar.Value, key, StringComparison.Ordinal)) {
                return pair.Value;
            }
        }
        return null;
    }

    private static DangerRuleData Load() {
        var assembly = typeof(DangerRuleData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.DangerClassification.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
