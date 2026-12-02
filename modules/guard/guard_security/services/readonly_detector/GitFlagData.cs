namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// Git 只读命令安全标志数据 — 从内嵌 <c>resources/guard/git_flags.yml</c> 读取。
/// <para>
/// yml 结构：<c>groups</c> 定义可复用标志组，<c>commands</c> 用 <c>include</c> 引用标志组
/// 再叠加自身 <c>flags</c>（后者覆盖前者），加载后即为每个命令的最终白名单。
/// </para>
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class GitFlagData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.git_flags.yml";

    private static readonly Lazy<GitFlagData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private GitFlagData(
        FrozenDictionary<string, FrozenDictionary<string, FlagArgType>> groups,
        FrozenDictionary<string, FrozenDictionary<string, FlagArgType>> commands) {
        Groups = groups;
        Commands = commands;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static GitFlagData Default => SharedLazy.Value;

    /// <summary>标志组名 → 标志表。</summary>
    internal FrozenDictionary<string, FrozenDictionary<string, FlagArgType>> Groups { get; }

    /// <summary>Git 命令（含子命令，如 <c>git stash show</c>）→ 合并后的安全标志表。</summary>
    internal FrozenDictionary<string, FrozenDictionary<string, FlagArgType>> Commands { get; }

    /// <summary>按命令取合并后的安全标志表；命令未定义即抛错。</summary>
    /// <param name="command">命令键（与 <c>commands</c> 下的键一致）。</param>
    /// <returns>安全标志表。</returns>
    internal FrozenDictionary<string, FlagArgType> Get(string command) {
        if (!Commands.TryGetValue(command, out var flags)) {
            throw new InvalidOperationException(
                $"[YAML-PARSE] embedded:{ResourceName} 缺少 Git 命令 '{command}' 的标志定义");
        }
        return flags;
    }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static GitFlagData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var groups = ParseGroups(root, source);
        return new GitFlagData(groups, ParseCommands(root, groups, source));
    }

    private static FrozenDictionary<string, FrozenDictionary<string, FlagArgType>> ParseGroups(
        YamlMappingNode root, string source) {
        var map = SimpleYaml.TryGetMapping(root, "groups", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'groups'");

        var groups = new Dictionary<string, FrozenDictionary<string, FlagArgType>>(StringComparer.Ordinal);
        foreach (var pair in map.Children) {
            var name = RequireKeyName(pair.Key, source, "groups 的组名必须是非空标量");
            var flags = ParseFlagMapping(pair.Value, source, $"groups.{name}");
            if (!groups.TryAdd(name, flags)) {
                throw SimpleYaml.Fail(source, pair.Key, $"标志组 '{name}' 重复");
            }
        }

        if (groups.Count == 0) {
            throw SimpleYaml.Fail(source, map, "'groups' 不能为空");
        }
        return groups.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static FrozenDictionary<string, FrozenDictionary<string, FlagArgType>> ParseCommands(
        YamlMappingNode root, FrozenDictionary<string, FrozenDictionary<string, FlagArgType>> groups, string source) {
        var map = SimpleYaml.TryGetMapping(root, "commands", source)
            ?? throw SimpleYaml.Fail(source, root, "缺少必填字段 'commands'");

        var commands = new Dictionary<string, FrozenDictionary<string, FlagArgType>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in map.Children) {
            var command = RequireKeyName(pair.Key, source, "'commands' 的命令名必须是非空标量");
            if (pair.Value is not YamlMappingNode commandMap) {
                throw SimpleYaml.Fail(source, pair.Value, $"commands.{command} 必须是映射");
            }

            var merged = new Dictionary<string, FlagArgType>(StringComparer.OrdinalIgnoreCase);
            if (SimpleYaml.TryGetSequence(commandMap, "include", source) is { } includeSequence) {
                foreach (var includeNode in includeSequence.Children) {
                    var groupName = RequireKeyName(includeNode, source,
                        $"commands.{command}.include 的元素必须是非空标量");
                    if (!groups.TryGetValue(groupName, out var groupFlags)) {
                        throw SimpleYaml.Fail(source, includeNode,
                            $"commands.{command} 引用了未定义的标志组 '{groupName}'");
                    }
                    foreach (var kvp in groupFlags) {
                        merged[kvp.Key] = kvp.Value;
                    }
                }
            }

            if (SimpleYaml.TryGetMapping(commandMap, "flags", source) is { } flagMap) {
                foreach (var kvp in ParseFlagEntries(flagMap, source, $"commands.{command}.flags")) {
                    merged[kvp.Key] = kvp.Value;
                }
            }

            if (merged.Count == 0) {
                throw SimpleYaml.Fail(source, commandMap, $"commands.{command} 不能为空（include 与 flags 至少一项）");
            }
            if (!commands.TryAdd(command, merged.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase))) {
                throw SimpleYaml.Fail(source, pair.Key, $"Git 命令 '{command}' 重复");
            }
        }

        if (commands.Count == 0) {
            throw SimpleYaml.Fail(source, map, "'commands' 不能为空");
        }
        return commands.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static FrozenDictionary<string, FlagArgType> ParseFlagMapping(YamlNode node, string source, string path) {
        if (node is not YamlMappingNode flagMap) {
            throw SimpleYaml.Fail(source, node, $"{path} 必须是映射");
        }

        var entries = ParseFlagEntries(flagMap, source, path).ToDictionary(StringComparer.OrdinalIgnoreCase);
        if (entries.Count == 0) {
            throw SimpleYaml.Fail(source, flagMap, $"{path} 不能为空");
        }
        return entries.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<KeyValuePair<string, FlagArgType>> ParseFlagEntries(
        YamlMappingNode flagMap, string source, string path) {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in flagMap.Children) {
            var flag = RequireKeyName(pair.Key, source, $"{path} 的标志名必须是非空标量");
            if (!seen.Add(flag)) {
                throw SimpleYaml.Fail(source, pair.Key, $"{path} 标志 '{flag}' 重复");
            }
            if (pair.Value is not YamlScalarNode valueScalar
                || valueScalar.Value is not { } rawValue
                || string.IsNullOrWhiteSpace(rawValue)) {
                throw SimpleYaml.Fail(source, pair.Value, $"{path}.{flag} 的值必须是非空标量");
            }
            yield return new KeyValuePair<string, FlagArgType>(flag, ParseArgType(rawValue, valueScalar, source,
                $"{path}.{flag}"));
        }
    }

    private static string RequireKeyName(YamlNode node, string source, string message) {
        if (node is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value)) {
            throw SimpleYaml.Fail(source, node, message);
        }
        return scalar.Value;
    }

    private static FlagArgType ParseArgType(string value, YamlScalarNode node, string source, string path) =>
        value.ToLowerInvariant() switch {
            "none" => FlagArgType.None,
            "required" => FlagArgType.Required,
            "optional" => FlagArgType.Optional,
            _ => throw SimpleYaml.Fail(source, node,
                $"'{path}' 的值非法，只允许 none / required / optional"),
        };

    private static GitFlagData Load() {
        var assembly = typeof(GitFlagData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
