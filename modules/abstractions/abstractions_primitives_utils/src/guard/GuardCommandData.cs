namespace JoinCode.Abstractions.Utils;

/// <summary>
/// 命令目录规则数据 — 从内嵌 <c>resources/guard/commands.yml</c> 读取（只读命令、xargs 安全目标、
/// 非创建型写入命令、Git 子命令清单、Git 内部路径模式）。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
public sealed class GuardCommandData {
    /// <summary>内嵌资源名。</summary>
    public const string ResourceName = "JoinCode.Guard.commands.yml";

    private static readonly Lazy<GuardCommandData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private GuardCommandData(
        FrozenSet<string> simpleReadOnly,
        FrozenSet<string> safeXargsTargets,
        FrozenSet<string> nonCreatingWriteCommands,
        FrozenSet<string> gitReadOnlySubcommands,
        FrozenSet<string> gitSafeSubcommands,
        FrozenSet<string> gitDangerousSubcommands,
        IReadOnlyList<Regex> gitInternalPatterns,
        FrozenSet<string> gitInternalPrefixes,
        FrozenSet<string> destructiveDeleteCommands) {
        SimpleReadOnly = simpleReadOnly;
        SafeXargsTargets = safeXargsTargets;
        NonCreatingWriteCommands = nonCreatingWriteCommands;
        GitReadOnlySubcommands = gitReadOnlySubcommands;
        GitSafeSubcommands = gitSafeSubcommands;
        GitDangerousSubcommands = gitDangerousSubcommands;
        GitInternalPatterns = gitInternalPatterns;
        GitInternalPrefixes = gitInternalPrefixes;
        DestructiveDeleteCommands = destructiveDeleteCommands;
    }

    /// <summary>内嵌默认数据。</summary>
    public static GuardCommandData Default => SharedLazy.Value;

    /// <summary>简单只读命令。</summary>
    public FrozenSet<string> SimpleReadOnly { get; }

    /// <summary>xargs 自动批准的安全目标命令。</summary>
    public FrozenSet<string> SafeXargsTargets { get; }

    /// <summary>非创建型写入命令。</summary>
    public FrozenSet<string> NonCreatingWriteCommands { get; }

    /// <summary>纯只读 Git 子命令。</summary>
    public FrozenSet<string> GitReadOnlySubcommands { get; }

    /// <summary>安全 Git 子命令（只读 + 部分写入）。</summary>
    public FrozenSet<string> GitSafeSubcommands { get; }

    /// <summary>危险 Git 子命令。</summary>
    public FrozenSet<string> GitDangerousSubcommands { get; }

    /// <summary>Git 内部路径模式（编译为正则）。</summary>
    public IReadOnlyList<Regex> GitInternalPatterns { get; }

    /// <summary>Git 内部路径前缀（bare-repo 攻击向量，路径已小写归一化）。</summary>
    public FrozenSet<string> GitInternalPrefixes { get; }

    /// <summary>删除类命令（路径大小写守卫的作用域）。</summary>
    public FrozenSet<string> DestructiveDeleteCommands { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识。</param>
    public static GuardCommandData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new GuardCommandData(
            ToSet(SimpleYaml.GetScalarList(root, "simple_read_only", source)),
            ToSet(SimpleYaml.GetScalarList(root, "safe_xargs_targets", source)),
            ToSet(SimpleYaml.GetScalarList(root, "non_creating_write_commands", source)),
            ToSet(SimpleYaml.GetScalarList(root, "git_read_only_subcommands", source)),
            ToSet(SimpleYaml.GetScalarList(root, "git_safe_subcommands", source)),
            ToSet(SimpleYaml.GetScalarList(root, "git_dangerous_subcommands", source)),
            SimpleYaml.GetScalarList(root, "git_internal_patterns", source)
                .Select(pattern => new Regex(pattern, RegexOptions.Compiled))
                .ToArray(),
            ToRequiredSet(root, "git_internal_prefixes", source),
            ToRequiredSet(root, "destructive_delete_commands", source));
    }

    private static FrozenSet<string> ToSet(IReadOnlyList<string> values) =>
        values.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static FrozenSet<string> ToRequiredSet(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }
        return ToSet(values);
    }

    private static GuardCommandData Load() {
        var assembly = typeof(GuardCommandData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Abstractions.Primitives.Utils.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
