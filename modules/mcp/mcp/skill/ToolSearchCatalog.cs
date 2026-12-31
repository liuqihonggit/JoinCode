namespace McpToolDispatch;

/// <summary>
/// 搜索结果中的一个工具视图 — canonical 名、所属分组、说明、别名与是否外部 MCP。
/// </summary>
public sealed record ToolSearchEntry(
    string Name,
    string Group,
    string Description,
    IReadOnlyList<string> Aliases,
    bool IsMcp,
    string? GroupName = null);

/// <summary>分组摘要 — 分组名 + 工具数。</summary>
public sealed record ToolGroupSummary(string Group, int Count);

/// <summary>
/// 统一工具搜索目录 — 将内嵌的 672 工具目录（base.yaml + 13 个 CLI 组）与运行时
/// MCP 注册表里的额外工具（远程 MCP 等）合并成一份可搜索列表。
/// <para>三者（tool_search / mcp_search / jcc tool find）共用该数据源，避免数量、名称、分组漂移。</para>
/// </summary>
public static class ToolSearchCatalog {
    /// <summary>
    /// 合并目录与 MCP 注册表：目录工具优先，注册表里不在目录中的工具追加为动态条目。
    /// </summary>
    public static IReadOnlyList<ToolSearchEntry> Build(
        IReadOnlyDictionary<ToolName, IToolHandler> registryTools,
        ToolCatalog? catalog = null) {
        catalog ??= ToolCatalog.LoadDefault();
        var result = new List<ToolSearchEntry>(catalog.Count + registryTools.Count);
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in catalog.All) {
            result.Add(new ToolSearchEntry(entry.Id, entry.Group, entry.Summary, entry.Aliases, false));
            covered.Add(entry.Id);
        }

        foreach (var pair in registryTools) {
            var toolKey = pair.Key.Value;
            if (covered.Contains(toolKey)) continue;
            var handler = pair.Value;
            if (!string.IsNullOrWhiteSpace(handler.Name) && catalog.Get(handler.Name) is not null) continue;
            var group = string.IsNullOrWhiteSpace(handler.Category) ? "其他" : handler.Category;
            result.Add(new ToolSearchEntry(toolKey, group, handler.Description ?? "", [], handler.Kind == ToolKind.Mcp, handler.GroupName));
            covered.Add(toolKey);
        }

        return result;
    }

    /// <summary>转换为 ToolSearchEngine 使用的延迟工具列表。</summary>
    public static IReadOnlyList<DeferredToolInfo> ToDeferredTools(IReadOnlyList<ToolSearchEntry> entries) =>
        entries.Select(entry => new DeferredToolInfo(
            entry.Name,
            entry.Description,
            null,
            entry.IsMcp,
            entry.Group,
            entry.GroupName,
            entry.Aliases)).ToArray();

    /// <summary>按 canonical 名建立查询索引（忽略大小写）。</summary>
    public static IReadOnlyDictionary<string, ToolSearchEntry> Index(IReadOnlyList<ToolSearchEntry> entries) {
        var map = new Dictionary<string, ToolSearchEntry>(entries.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries) map[entry.Name] = entry;
        return map;
    }

    /// <summary>
    /// 列出分组摘要（名称 + 工具数）— 供 list_groups / mcp_search 渲染，
    /// 取代把分组名当工具名查描述产生的「no description」垃圾行。
    /// </summary>
    public static IReadOnlyList<ToolGroupSummary> GroupCounts(IReadOnlyList<ToolSearchEntry> entries) =>
        entries
            .GroupBy(entry => entry.Group, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ToolGroupSummary(group.Key, group.Count()))
            .OrderBy(item => item.Group, StringComparer.OrdinalIgnoreCase)
            .ToArray();
}