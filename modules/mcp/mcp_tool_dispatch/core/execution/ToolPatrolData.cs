namespace McpToolDispatch;

/// <summary>
/// 工具巡检副作用词表 — 从内嵌 <c>resources/mcp/tool_patrol.yml</c> 读取。
/// <para>词表改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class ToolPatrolData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.McpToolDispatch.tool_patrol.yml";

    private static readonly Lazy<ToolPatrolData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private ToolPatrolData(FrozenSet<string> gitSideEffectTools, FrozenSet<string> networkSideEffectTools) {
        GitSideEffectTools = gitSideEffectTools;
        NetworkSideEffectTools = networkSideEffectTools;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static ToolPatrolData Default => SharedLazy.Value;

    /// <summary>有真实 git 副作用的工具。</summary>
    internal FrozenSet<string> GitSideEffectTools { get; }

    /// <summary>有真实网络副作用的工具。</summary>
    internal FrozenSet<string> NetworkSideEffectTools { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static ToolPatrolData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var gitTools = ParseToolSet(root, "git_side_effect_tools", source);
        var networkTools = ParseToolSet(root, "network_side_effect_tools", source);
        return new ToolPatrolData(gitTools, networkTools);
    }

    private static FrozenSet<string> ParseToolSet(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }

        var tools = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values) {
            if (string.IsNullOrWhiteSpace(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素不能为空");
            }
            if (!tools.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素 '{value}' 重复");
            }
        }
        return tools.ToFrozenSet(StringComparer.Ordinal);
    }

    private static ToolPatrolData Load() {
        var assembly = typeof(ToolPatrolData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[YAML-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 McpToolDispatch.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
