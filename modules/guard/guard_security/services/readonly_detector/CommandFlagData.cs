namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// 只读命令安全标志数据 — 从内嵌 <c>resources/guard/command_flags.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class CommandFlagData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.command_flags.yml";

    private static readonly Lazy<CommandFlagData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private CommandFlagData(
        FrozenDictionary<string, FrozenDictionary<string, FlagArgType>> nonGitFlags,
        FrozenSet<string> findDangerousArgs,
        FrozenSet<string> tputDangerousFlags,
        FrozenSet<string> tputDangerousCapabilities,
        FrozenSet<string> lsofDangerousPrefixes,
        FrozenSet<string> pyrightDangerousFlags) {
        NonGitFlags = nonGitFlags;
        FindDangerousArgs = findDangerousArgs;
        TputDangerousFlags = tputDangerousFlags;
        TputDangerousCapabilities = tputDangerousCapabilities;
        LsofDangerousPrefixes = lsofDangerousPrefixes;
        PyrightDangerousFlags = pyrightDangerousFlags;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static CommandFlagData Default => SharedLazy.Value;

    /// <summary>命令名 → 安全标志白名单。</summary>
    internal FrozenDictionary<string, FrozenDictionary<string, FlagArgType>> NonGitFlags { get; }

    /// <summary>find 的危险操作参数。</summary>
    internal FrozenSet<string> FindDangerousArgs { get; }

    /// <summary>tput 的危险标志。</summary>
    internal FrozenSet<string> TputDangerousFlags { get; }

    /// <summary>tput 的危险能力名。</summary>
    internal FrozenSet<string> TputDangerousCapabilities { get; }

    /// <summary>lsof 的危险参数前缀。</summary>
    internal FrozenSet<string> LsofDangerousPrefixes { get; }

    /// <summary>pyright 的危险标志。</summary>
    internal FrozenSet<string> PyrightDangerousFlags { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static CommandFlagData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new CommandFlagData(
            ParseNonGitFlags(root, source),
            ParseSet(root, "find_dangerous_args", source),
            ParseSet(root, "tput_dangerous_flags", source),
            ParseSet(root, "tput_dangerous_capabilities", source),
            ParseSet(root, "lsof_dangerous_prefixes", source),
            ParseSet(root, "pyright_dangerous_flags", source));
    }

    private static FrozenDictionary<string, FrozenDictionary<string, FlagArgType>> ParseNonGitFlags(
        YamlMappingNode root, string source) {
        const string key = "non_git";
        var map = SimpleYaml.TryGetMapping(root, key, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'");

        var commands = new Dictionary<string, FrozenDictionary<string, FlagArgType>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map.Children) {
            if (pair.Key is not YamlScalarNode commandScalar || string.IsNullOrWhiteSpace(commandScalar.Value)) {
                throw SimpleYaml.Fail(source, pair.Key, $"'{key}' 的命令名必须是非空标量");
            }
            if (pair.Value is not YamlMappingNode flagMap) {
                throw SimpleYaml.Fail(source, pair.Value, $"'{key}.{commandScalar.Value}' 必须是映射");
            }

            var flags = new Dictionary<string, FlagArgType>(StringComparer.OrdinalIgnoreCase);
            foreach (var flagPair in flagMap.Children) {
                if (flagPair.Key is not YamlScalarNode flagScalar || string.IsNullOrWhiteSpace(flagScalar.Value)) {
                    throw SimpleYaml.Fail(source, flagPair.Key, $"'{key}.{commandScalar.Value}' 的标志名必须是非空标量");
                }
                if (flagPair.Value is not YamlScalarNode valueScalar
                    || valueScalar.Value is not { } rawValue
                    || string.IsNullOrWhiteSpace(rawValue)) {
                    throw SimpleYaml.Fail(source, flagPair.Value,
                        $"'{key}.{commandScalar.Value}.{flagScalar.Value}' 的值必须是非空标量");
                }
                if (!flags.TryAdd(flagScalar.Value,
                        ParseArgType(rawValue, valueScalar, source, $"{key}.{commandScalar.Value}"))) {
                    throw SimpleYaml.Fail(source, flagPair.Key,
                        $"'{key}.{commandScalar.Value}' 标志 '{flagScalar.Value}' 重复");
                }
            }

            if (flags.Count == 0) {
                throw SimpleYaml.Fail(source, flagMap, $"'{key}.{commandScalar.Value}' 不能为空");
            }
            if (!commands.TryAdd(commandScalar.Value, flags.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase))) {
                throw SimpleYaml.Fail(source, pair.Key, $"'{key}' 命令 '{commandScalar.Value}' 重复");
            }
        }

        if (commands.Count == 0) {
            throw SimpleYaml.Fail(source, map, $"'{key}' 不能为空");
        }
        return commands.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static FlagArgType ParseArgType(string value, YamlScalarNode node, string source, string path) =>
        value.ToLowerInvariant() switch {
            "none" => FlagArgType.None,
            "required" => FlagArgType.Required,
            "optional" => FlagArgType.Optional,
            _ => throw SimpleYaml.Fail(source, node,
                $"'{path}.{value}' 的值非法，只允许 none / required / optional"),
        };

    private static FrozenSet<string> ParseSet(YamlMappingNode root, string key, string source) {
        var sequence = SimpleYaml.TryGetSequence(root, key, source)
            ?? throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'");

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

    private static CommandFlagData Load() {
        var assembly = typeof(CommandFlagData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
