namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// Bash 正则检查规则数据 — 从内嵌 <c>resources/guard/bash_regex_checks.yml</c> 读取。
/// <para>规则改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class BashRegexChecksData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.bash_regex_checks.yml";

    private static readonly Lazy<BashRegexChecksData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private BashRegexChecksData(FrozenSet<string> commandPrefixSkips, FrozenSet<char> shellOperators) {
        CommandPrefixSkips = commandPrefixSkips;
        ShellOperators = shellOperators;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static BashRegexChecksData Default => SharedLazy.Value;

    /// <summary>命令前缀跳过 token（区分大小写）。</summary>
    internal FrozenSet<string> CommandPrefixSkips { get; }

    /// <summary>Shell 控制/重定向运算符字符。</summary>
    internal FrozenSet<char> ShellOperators { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static BashRegexChecksData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var values = SimpleYaml.GetScalarList(root, "command_prefix_skips", source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'command_prefix_skips'（不允许为空）");
        }

        var skips = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values) {
            if (!skips.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'command_prefix_skips' 元素 '{value}' 重复");
            }
        }

        var operatorValues = SimpleYaml.GetScalarList(root, "shell_operators", source);
        if (operatorValues.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'shell_operators'（不允许为空）");
        }

        var operators = new HashSet<char>();
        foreach (var value in operatorValues) {
            if (value.Length != 1) {
                throw SimpleYaml.Fail(source, root, $"'shell_operators' 元素 '{value}' 必须是单个字符");
            }
            if (!operators.Add(value[0])) {
                throw SimpleYaml.Fail(source, root, $"'shell_operators' 元素 '{value}' 重复");
            }
        }

        return new BashRegexChecksData(
            skips.ToFrozenSet(StringComparer.Ordinal),
            operators.ToFrozenSet());
    }

    private static BashRegexChecksData Load() {
        var assembly = typeof(BashRegexChecksData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Security.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
