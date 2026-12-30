namespace McpToolDispatch;

/// <summary>
/// 上下文地图按需检索核心（DSG084 / ADR 0266）— 宿主工具 <c>recall_map</c> 与
/// <c>jcc tool call recall_map</c> 子进程共用同一份读取逻辑，只依赖索引存储与会话 id。
/// </summary>
public sealed class RecallMapReader {
    private readonly IContextMapIndexStore _store;

    /// <summary>初始化上下文地图读取器。</summary>
    /// <param name="store">上下文 map 索引存储。</param>
    public RecallMapReader(IContextMapIndexStore store) {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <summary>按 map_id 下钻摘要/子节点，或 read=true 读回归档原文；省略 map_id 时列出根与上次会话入口。</summary>
    /// <param name="sessionId">目标会话。</param>
    /// <param name="mapId">节点标识（裸 map-... 或 map[...] 形式）；省略为列表入口。</param>
    /// <param name="read">为 true 时返回该节点的原始消息片段。</param>
    /// <param name="query">摘要/原文关键词检索；与 map_id 同时给出时过滤原文片段。</param>
    /// <param name="limit">最大命中条数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>检索结果文本。</returns>
    public async Task<string> ReadAsync(
        SessionId sessionId,
        MapId? mapId,
        bool read,
        string? query,
        int limit,
        CancellationToken cancellationToken) {
        var normalizedId = NormalizeMapId(mapId?.Value);
        if (!string.IsNullOrWhiteSpace(query) && normalizedId.Length == 0)
            return await SearchAsync(sessionId, query.Trim(), limit, cancellationToken).ConfigureAwait(false);
        if (normalizedId.Length > 0)
            return await ReadNodeAsync(sessionId, MapId.From(normalizedId), read, query, limit, cancellationToken).ConfigureAwait(false);
        return await ListRootsAsync(sessionId, cancellationToken).ConfigureAwait(false);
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
        var previous = sessions.FirstOrDefault(s => !string.Equals(s.SessionId.Value, sessionId.Value, StringComparison.Ordinal));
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
        SessionId sessionId, MapId nodeId, bool read, string? query, int limit, CancellationToken cancellationToken) {
        var node = await _store.GetNodeAsync(sessionId, ContextNodeId.From(nodeId.Value), cancellationToken).ConfigureAwait(false);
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

    /// <summary>规范化 map_id：去掉 map[...] 包装与空白；空值返回空串。</summary>
    /// <param name="raw">原始入参。</param>
    /// <returns>规范化节点 id。</returns>
    public static string NormalizeMapId(string? raw) {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var text = raw.Trim();
        if (text.StartsWith("map[", StringComparison.OrdinalIgnoreCase) && text.EndsWith(']')) {
            text = text[4..^1].Trim();
        }
        return text;
    }
}