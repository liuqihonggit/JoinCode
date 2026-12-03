namespace McpClient.Auth;

/// <summary>
/// MCP 工具折叠分类词表 — 从内嵌 <c>resources/mcp/tool_collapse.yml</c> 读取。
/// <para>词表改动只改 yml，此处只做解析与冻结；解析失败即抛错（fail-closed），不静默降级。</para>
/// </summary>
internal sealed class McpToolCollapseData {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Mcp.tool_collapse.yml";

    private static readonly Lazy<McpToolCollapseData> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private McpToolCollapseData(FrozenSet<string> searchTools, FrozenSet<string> readTools) {
        SearchTools = searchTools;
        ReadTools = readTools;
    }

    /// <summary>内嵌默认数据。</summary>
    internal static McpToolCollapseData Default => SharedLazy.Value;

    /// <summary>搜索类工具白名单（已规范化的小写下划线名）。</summary>
    internal FrozenSet<string> SearchTools { get; }

    /// <summary>读取类工具白名单（已规范化的小写下划线名）。</summary>
    internal FrozenSet<string> ReadTools { get; }

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径），出现在错误信息里。</param>
    /// <returns>解析结果。</returns>
    internal static McpToolCollapseData Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        return new McpToolCollapseData(
            ParseToolSet(root, "search_tools", source),
            ParseToolSet(root, "read_tools", source));
    }

    private static FrozenSet<string> ParseToolSet(YamlMappingNode root, string key, string source) {
        var values = SimpleYaml.GetScalarList(root, key, source);
        if (values.Count == 0) {
            throw SimpleYaml.Fail(source, root, $"缺少必填字段 '{key}'（不允许为空）");
        }

        var tools = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values) {
            if (string.IsNullOrWhiteSpace(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素不能为空");
            }
            if (!tools.Add(value)) {
                throw SimpleYaml.Fail(source, root, $"'{key}' 元素 '{value}' 重复");
            }
        }
        return tools.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static McpToolCollapseData Load() {
        var assembly = typeof(McpToolCollapseData).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[YAML-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Mcp.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
