namespace Core.Security.Sandbox.Providers;

/// <summary>
/// Bubblewrap 沙箱配置数据 — 从内嵌 <c>resources/guard/bwrap.yml</c> 读取。
/// <para>配置改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class BwrapCommandBuilderData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Guard.bwrap.yml";

    private static readonly Lazy<BwrapCommandBuilderData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private BwrapCommandBuilderData(string[] baseSystemPaths) {
        BaseSystemPaths = baseSystemPaths;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static BwrapCommandBuilderData Default => SharedLazy.Value;

    /// <summary>基础只读系统路径（保持 yml 声明顺序）。</summary>
    internal string[] BaseSystemPaths { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static BwrapCommandBuilderData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var values = SimpleYaml.GetScalarList(root, "base_system_paths", source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'base_system_paths'（不允许为空）");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values) {
            if (!seen.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'base_system_paths' 元素 '{value}' 重复");
            }
        }
        return new BwrapCommandBuilderData([.. values]);
    }

    private static BwrapCommandBuilderData Load() {
        var assembly = typeof(BwrapCommandBuilderData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[GUARD-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Guard.Sandbox.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
