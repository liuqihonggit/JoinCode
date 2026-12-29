namespace McpToolDispatch;

/// <summary>
/// 上下文地图按需检索工具（DSG084）— 默认不可见；压缩切窗注入 map 指针后才进入模型工具面。
/// 支持 map_id 下钻摘要/子节点、按 id 读原文片段与关键词检索，返回受 ContextMapRetrieval.MaxTokens 限制。
/// </summary>
[McpToolDispatch(ToolCategory.Notebook, Optional = true)]
public partial class RecallMapToolHandlers {
    private readonly IContextMapIndexStore _store;
    private readonly IChatContextManager? _contextManager;
    private readonly ILogger<RecallMapToolHandlers>? _logger;

    /// <summary>初始化上下文地图检索处理器。</summary>
    /// <param name="store">上下文 map 索引存储。</param>
    /// <param name="contextManager">当前会话上下文（取 SessionId）。</param>
    /// <param name="logger">可选日志记录器。</param>
    public RecallMapToolHandlers(
        IContextMapIndexStore store,
        IChatContextManager? contextManager = null,
        ILogger<RecallMapToolHandlers>? logger = null) {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _contextManager = contextManager;
        _logger = logger;
    }

    /// <summary>
    /// 按 map_id 下钻 map 节点摘要/子节点，或按 read=true 读回被归档的原文片段；省略 map_id 时列出当前根与上次会话入口。
    /// </summary>
    /// <param name="map_id">节点标识（裸 map-... 或 map[...] 形式）；省略为列表入口。</param>
    /// <param name="read">为 true 时返回该节点的原始消息片段。</param>
    /// <param name="query">摘要/原文关键词检索；与 map_id 同时给出时过滤原文片段。</param>
    /// <param name="limit">最大命中条数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>检索结果文本。</returns>
    [McpTool(SystemToolNameEnumConstants.RecallMap,
        "Read the session context map by map_id (root summary, child ids, or original message fragments) to recover archived details; omit map_id to list the current root and last archived session.",
        "notebook")]
    public async Task<ToolResult> RecallMapAsync(
        [McpToolParameter("Map node id in bare map-... or map[...] form; omit to list current root and last session entry", Required = false)] string? map_id = null,
        [McpToolParameter("When true and map_id is given, return original archived message fragments from that node", Required = false)] bool read = false,
        [McpToolParameter("Keyword to search map summaries and archived message text", Required = false)] string? query = null,
        [McpToolParameter("Maximum number of results", Required = false)] int limit = 5,
        CancellationToken cancellationToken = default) {
        try {
            if (!JccAiContextMapMode.Retrieval) {
                return ToolResultBuilder.Error().WithText("recall_map is disabled (ContextMapRetrieval=0).").Build();
            }
            var sessionId = _contextManager?.SessionId ?? SessionId.From("default");
            var maxChars = Math.Max(1, FeatureFlagCatalog.GetInt("ContextMapRetrieval.MaxTokens")) * 4;
            var normalizedId = NormalizeMapId(map_id);
            string text;
            if (!string.IsNullOrWhiteSpace(query) && normalizedId.Length == 0) {
                text = await SearchAsync(sessionId, query.Trim(), limit, cancellationToken).ConfigureAwait(false);
            } else if (normalizedId.Length > 0) {
                text = await ReadNodeAsync(sessionId, normalizedId, read, query, limit, cancellationToken).ConfigureAwait(false);
            } else {
                text = await ListRootsAsync(sessionId, cancellationToken).ConfigureAwait(false);
            }
            if (text.Length > maxChars) {
                text = text[..maxChars] + "\n…（recall_map 已按 token 上限截断）";
                _logger?.LogWarning("[CTX-MAP] recall_map truncated at {MaxChars} chars", maxChars);
            }
            return ToolResultBuilder.Success().WithText(text).Build();
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            _logger?.LogError(ex, "recall_map failed");
            return ToolResultBuilder.Error().WithText($"recall_map failed: {ex.Message}").Build();
        }
    }

    private async Task<string> ListRootsAsync(SessionId sessionId, CancellationToken cancellationToken) {
        var sb = new StringBuilder();
        var current = await _store.GetSessionIndexAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (current is null) {
            sb.AppendLine("Current session has no context map yet.");
        } else {
            sb.AppendLine($"Current session: {sessionId.Value}");
            sb.AppendLine($"  root={current.RootMapId} archived={current.ArchivedCount} nodes={current.Nodes.Count}");
            sb.AppendLine($"  hint: recall_map(map_id=\"{current.RootMapId}\")");
        }
        var sessions = await _store.ListSessionsAsync(cancellationToken).ConfigureAwait(false);
        var previous = sessions.FirstOrDefault(s => !string.Equals(s.SessionId, sessionId.Value, StringComparison.Ordinal));
        if (previous is null) {
            sb.AppendLine("Last session: none");
        } else {
            sb.AppendLine($"Last session: {previous.SessionId} lastActive={previous.LastActiveAt}");
            sb.AppendLine($"  root={previous.RootMapId} hint: recall_map(map_id=\"{previous.RootMapId}\")");
        }
        return sb.ToString().TrimEnd();
    }

    private async Task<string> SearchAsync(SessionId sessionId, string query, int limit, CancellationToken cancellationToken) {
        var hits = await _store.SearchAsync(sessionId, query, Math.Clamp(limit, 1, 50), cancellationToken).ConfigureAwait(false);
        if (hits.Count == 0) return $"No map nodes matched '{query}' in session {sessionId.Value}.";
        var sb = new StringBuilder();
        sb.AppendLine($"Found {hits.Count} map node(s) matching '{query}':");
        foreach (var hit in hits) {
            sb.AppendLine($"  [{hit.NodeId}] range={hit.RangeStart}-{hit.RangeEnd} summary={hit.SummaryPreview}");
            sb.AppendLine($"    next: recall_map(map_id=\"{hit.NodeId}\") or recall_map(map_id=\"{hit.NodeId}\", read=true)");
        }
        return sb.ToString().TrimEnd();
    }

    private async Task<string> ReadNodeAsync(
        SessionId sessionId, string nodeId, bool read, string? query, int limit, CancellationToken cancellationToken) {
        var node = await _store.GetNodeAsync(sessionId, nodeId, cancellationToken).ConfigureAwait(false);
        if (node is null) {
            return $"Map node '{nodeId}' not found in session {sessionId.Value}. Call recall_map() to list the current root.";
        }
        var sb = new StringBuilder();
        sb.AppendLine($"[{node.NodeId}] kind={node.Kind} range={node.RangeStart}-{node.RangeEnd} tokens={node.TokenCount}");
        if (read) {
            AppendRawMessages(sb, node, query, Math.Clamp(limit, 1, 50));
            return sb.ToString().TrimEnd();
        }
        AppendSummary(sb, node);
        if (node.ChildIds.Count > 0) {
            sb.AppendLine($"Children: {string.Join(", ", node.ChildIds)}");
            sb.AppendLine($"next: recall_map(map_id=\"{node.ChildIds[0]}\") to drill down, or read=true to read original fragments");
        }
        return sb.ToString().TrimEnd();
    }

    private static void AppendSummary(StringBuilder sb, ContextMapNode node) {
        AppendSection(sb, "【摘要】", node.Summary.Brief);
        AppendSection(sb, "【关键事实】", node.Summary.KeyFacts);
        AppendSection(sb, "【文件与命令】", node.Summary.FilesAndCommands);
        AppendSection(sb, "【错误与修复】", node.Summary.ErrorsAndFixes);
        AppendSection(sb, "【未决问题】", node.Summary.OpenQuestions);
    }

    private static void AppendSection(StringBuilder sb, string title, string? text) {
        if (string.IsNullOrWhiteSpace(text)) return;
        sb.AppendLine(title);
        sb.AppendLine(text.Trim());
    }

    private static void AppendRawMessages(StringBuilder sb, ContextMapNode node, string? query, int limit) {
        if (node.Messages.Count == 0) {
            sb.AppendLine("(no original messages stored on this node)");
            return;
        }
        var needle = query?.Trim();
        var hits = 0;
        foreach (var message in node.Messages) {
            if (hits >= limit) break;
            if (needle is { Length: > 0 } && !message.Content.Contains(needle, StringComparison.OrdinalIgnoreCase)) continue;
            var tool = string.IsNullOrWhiteSpace(message.ToolName) ? string.Empty : $" tool={message.ToolName}";
            sb.AppendLine($"[{message.Role}{tool}] {message.Content}");
            hits++;
        }
        if (hits == 0) sb.AppendLine($"(no messages matched '{query}')");
    }

    private static string NormalizeMapId(string? raw) {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var text = raw.Trim();
        if (text.StartsWith("map[", StringComparison.OrdinalIgnoreCase) && text.EndsWith(']')) {
            text = text[4..^1].Trim();
        }
        return text;
    }
}
