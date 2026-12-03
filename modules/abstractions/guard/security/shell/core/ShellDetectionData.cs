namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// Shell 类型检测词表数据 — 从内嵌 <c>resources/guard/shell_detection.yml</c> 读取。
/// <para>词表改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class ShellDetectionData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.shell_detection.yml";

    private static readonly Lazy<ShellDetectionData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private ShellDetectionData(FrozenSet<string> powerShellIndicators, FrozenSet<string> bashIndicators) {
        PowerShellIndicators = powerShellIndicators;
        BashIndicators = bashIndicators;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static ShellDetectionData Default => SharedLazy.Value;

    /// <summary>PowerShell 检测标记（大小写不敏感）。</summary>
    internal FrozenSet<string> PowerShellIndicators { get; }

    /// <summary>Bash 检测标记（大小写不敏感）。</summary>
    internal FrozenSet<string> BashIndicators { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static ShellDetectionData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new ShellDetectionData(
            ParseRequiredSet(root, "powershell_indicators", source),
            ParseRequiredSet(root, "bash_indicators", source));
    }

    private static FrozenSet<string> ParseRequiredSet(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (!set.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素 '{value}' 重复");
            }
        }
        return set.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static ShellDetectionData Load() {
        var assembly = typeof(ShellDetectionData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Abstractions.Guard.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
