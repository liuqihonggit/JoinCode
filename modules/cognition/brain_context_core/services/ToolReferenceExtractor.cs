namespace Core.Context;

/// <summary>
/// 工具引用提取器，从消息历史的元数据/指针中收集已发现的工具名称（DSG084 起支持任意角色消息）。
/// </summary>
public static class ToolReferenceExtractor {
    private const string ContextMapPointerMarker = "[context-map:";

    /// <summary>
    /// 从消息列表中提取所有被引用的工具的名称
    /// </summary>
    /// <param name="history">消息历史</param>
    /// <returns>已发现的工具名称集合</returns>
    public static HashSet<string> ExtractDiscoveredToolNames(MessageList history) {
        ArgumentNullException.ThrowIfNull(history);
        return ExtractCore(history);
    }

    /// <summary>
    /// 从消息列表中提取所有被引用工具的名称
    /// </summary>
    /// <param name="messages">消息列表</param>
    /// <returns>已发现的工具名称集合</returns>
    public static HashSet<string> ExtractDiscoveredToolNames(IReadOnlyList<ApiMessage> messages) {
        ArgumentNullException.ThrowIfNull(messages);
        return ExtractCore(messages);
    }

    private static HashSet<string> ExtractCore(IEnumerable<ApiMessage> messages) {
        var discovered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var msg in messages) {
            // 任意角色消息的 ToolReferences 元数据都算已发现（指针消息由压缩处理器写入）。
            if (msg.Metadata is not null
                && msg.Metadata.TryGetValue("ToolReferences", out var refsEl)
                && refsEl.ValueKind == JsonValueKind.Array) {
                foreach (var item in refsEl.EnumerateArray()) {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { } name)
                        discovered.Add(name);
                }
            }
            // DSG084：窗口内出现 [context-map: root=...] 指针即视为已发现 recall_map（Anthropic 延迟过滤据此展开真实 schema）。
            if (!string.IsNullOrEmpty(msg.Content) && msg.Content.Contains(ContextMapPointerMarker, StringComparison.Ordinal))
                discovered.Add("recall_map");
        }
        return discovered;
    }
}
