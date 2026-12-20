

namespace McpToolDispatch;

/// <summary>
/// 工具搜索处理器 — 提供按关键词、精确选择、分组下钻等方式搜索可用工具的功能
/// </summary>
[McpToolDispatch(SystemToolNameEnumConstants.ToolSearch, Optional = true, Kind = ToolKind.System)]
public partial class ToolSearchToolHandlers {
    private readonly IMcpToolRegistry _toolRegistry;
    private readonly ILogger<ToolSearchToolHandlers>? _logger;

    /// <summary>
    /// 初始化 <see cref="ToolSearchToolHandlers"/> 实例
    /// </summary>
    /// <param name="toolRegistry">MCP 工具注册表</param>
    /// <param name="logger">日志记录器（可选）</param>
    public ToolSearchToolHandlers(IMcpToolRegistry toolRegistry, ILogger<ToolSearchToolHandlers>? logger = null) {
        _toolRegistry = toolRegistry ?? throw new ArgumentNullException(nameof(toolRegistry));
        _logger = logger;
    }

    /// <summary>
    /// 按关键词或精确选择搜索可用工具
    /// </summary>
    /// <param name="query">搜索查询：关键词搜索、'select:Name1,Name2' 精确选择、'+name' 必含项、'map[主分组]'/'map[主分组][子分组]'/'map[主分组][子分组][工具名]' 分组下钻、'list_groups' 列出全部分组</param>
    /// <param name="max_results">最大结果数（可选，默认 10）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具执行结果</returns>
    [McpTool(SystemToolNameEnumConstants.ToolSearch, "Search available tools by keyword or exact selection", "system")]
    public async Task<ToolResult> SearchToolsAsync(
        [McpToolParameter("Search query: keyword search, 'select:Name1,Name2' for exact selection, '+name' for must-include, 'map[主分组]'/'map[主分组][子分组]'/'map[主分组][子分组][工具名]' to drill into groups, 'list_groups' to list all groups")] string query,
        [McpToolParameter("Maximum number of results (optional, default 10)", Required = false)] int? max_results = 10,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(query))
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ToolSearchQueryCannotBeEmpty)).Build();

        try {
            var allTools = await _toolRegistry.GetAllToolsAsync(cancellationToken).ConfigureAwait(false);
            var entries = ToolSearchCatalog.Build(allTools);
            var entryIndex = ToolSearchCatalog.Index(entries);

            var response = new System.Text.StringBuilder();
            response.AppendLine(L.T(StringKey.ToolSearchResultTitle, query));
            response.AppendLine();

            if (query.Equals("list_groups", StringComparison.OrdinalIgnoreCase)) {
                var groups = ToolSearchCatalog.GroupCounts(entries);
                foreach (var summary in groups)
                    response.AppendLine($"[{summary.Group}] {summary.Count}");
                response.AppendLine();
                response.AppendLine(L.T(StringKey.ToolSearchGroupListSummary, groups.Count, entries.Count));
                return ToolResultBuilder.Success().WithText(response.ToString()).Build();
            }

            var engine = new ToolSearchEngine(ToolSearchCatalog.ToDeferredTools(entries));
            var result = engine.Search(query, max_results ?? 10);

            if (result.MatchedToolNames.Count == 0) {
                response.AppendLine(L.T(StringKey.ToolSearchNoMatchingTools));
                response.AppendLine(L.T(StringKey.ToolSearchRegisteredToolsCount, entries.Count));
            } else {
                foreach (var name in result.MatchedToolNames) {
                    AppendToolEntry(response, name, entryIndex);
                }

                response.AppendLine();
                response.AppendLine(L.T(StringKey.ToolSearchMatchedCount, result.MatchedToolNames.Count, entries.Count));
            }

            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        } catch (OperationCanceledException) { throw; } catch (Exception ex) {
            _logger?.LogError(ex, L.T(StringKey.ToolSearchFailedLog));
            return ToolResultBuilder.Error().WithText(L.T(StringKey.ToolSearchFailed, ex.Message)).Build();
        }
    }

    /// <summary>
    /// 追加单个工具条目到响应 — 恒带 [分组] 路径（与 CLI 分组目录 / primary 同源）
    /// </summary>
    private static void AppendToolEntry(System.Text.StringBuilder response, string name, IReadOnlyDictionary<string, ToolSearchEntry> entryIndex) {
        if (!entryIndex.TryGetValue(name, out var entry)) {
            response.AppendLine($"- {name}: no description");
            return;
        }
        var path = entry.GroupName is null ? entry.Group : $"{entry.Group}[{entry.GroupName}]";
        response.AppendLine($"[{path}] {name}: {entry.Description}");
    }
}