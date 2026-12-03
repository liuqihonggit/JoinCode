namespace JoinCode.Abstractions.Security;

/// <summary>
/// 后台执行策略数据 — 从内嵌 <c>resources/guard/background_execution.yml</c> 读取。
/// <para>策略改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class BackgroundExecutionPolicyData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.background_execution.yml";

    private static readonly Lazy<BackgroundExecutionPolicyData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private BackgroundExecutionPolicyData(FrozenSet<string> allowedTools, FrozenSet<string> deniedTools) {
        AllowedTools = allowedTools;
        DeniedTools = deniedTools;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static BackgroundExecutionPolicyData Default => SharedLazy.Value;

    /// <summary>后台允许的工具集合（大小写不敏感）。</summary>
    internal FrozenSet<string> AllowedTools { get; }

    /// <summary>后台拒绝的工具集合（大小写不敏感）。</summary>
    internal FrozenSet<string> DeniedTools { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static BackgroundExecutionPolicyData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new BackgroundExecutionPolicyData(
            ParseRequiredSet(root, "allowed_tools", source),
            ParseRequiredSet(root, "denied_tools", source));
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

    private static BackgroundExecutionPolicyData Load() {
        var assembly = typeof(BackgroundExecutionPolicyData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Abstractions.Guard.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
