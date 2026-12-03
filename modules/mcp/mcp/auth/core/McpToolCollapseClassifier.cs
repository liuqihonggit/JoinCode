namespace McpClient.Auth;

/// <summary>
/// MCP 工具折叠分类器 — 对齐 TS classifyMcpToolForCollapse
/// 将 MCP 工具分类为"搜索"或"读取"操作，用于 UI 折叠显示
/// </summary>
public static partial class McpToolCollapseClassifier {
    /// <summary>
    /// 分类结果 — 对齐 TS { isSearch: boolean; isRead: boolean }
    /// </summary>
    public sealed class CollapseClassification {
        /// <summary>是否为搜索类工具</summary>
        public bool IsSearch { get; init; }

        /// <summary>是否为读取类工具</summary>
        public bool IsRead { get; init; }
    }

    /// <summary>
    /// 对工具名进行分类 — 对齐 TS classifyMcpToolForCollapse
    /// </summary>
    /// <param name="toolName">工具名称（camelCase/kebab-case/snake_case 均可）</param>
    /// <returns>分类结果（IsSearch/IsRead 互不排斥，可同时为 true）</returns>
    public static CollapseClassification Classify(string toolName) {
        ArgumentException.ThrowIfNullOrEmpty(toolName);
        var normalized = Normalize(toolName);
        var data = McpToolCollapseData.Default;
        return new CollapseClassification {
            IsSearch = data.SearchTools.Contains(normalized),
            IsRead = data.ReadTools.Contains(normalized)
        };
    }

    /// <summary>
    /// 名称规范化 — 对齐 TS normalize
    /// camelCase → snake_case, kebab-case → snake_case, toLowerCase
    /// </summary>
    private static string Normalize(string name) {
        return CamelCaseRegex().Replace(name, "$1_$2")
            .Replace('-', '_')
            .ToLowerInvariant();
    }

    // 搜索类/读取类工具白名单（对齐 TS SEARCH_TOOLS/READ_TOOLS）来自
    // resources/mcp/tool_collapse.yml，由 McpToolCollapseData 解析并冻结。

    [GeneratedRegex(@"([a-z])([A-Z])", RegexOptions.Compiled)]
    private static partial Regex CamelCaseRegex();
}