namespace Core.Context;

/// <summary>
/// Transcript 差量构建 — 按「排除 System 后的对话消息」切分，会话持久化路径单一实现。
/// <para>
/// 回合中会注入新的动态 System 消息（插在列表前部），若用含 System 的总数做索引，
/// 差量起点会错位并把上一轮 assistant 重复落盘。所有路径统一按对话消息索引。
/// </para>
/// </summary>
public static class TranscriptDeltaBuilder {
    /// <summary>统计对话消息数（排除 System）— 作为差量基线。</summary>
    public static int ConversationCount(IReadOnlyList<ApiMessage> snapshot) {
        var count = 0;
        for (var i = 0; i < snapshot.Count; i++) {
            if (snapshot[i].Role != MessageRole.System) count++;
        }
        return count;
    }

    /// <summary>构建 transcript 增量条目。</summary>
    /// <param name="snapshot">回合结束时的完整消息快照。</param>
    /// <param name="startConversationCount">回合开始时的对话消息数（<see cref="ConversationCount"/>）。</param>
    /// <param name="modelId">本轮模型标识。</param>
    /// <param name="queryId">本回合查询身份（并发落盘归因，可空）。</param>
    /// <param name="turnSeq">会话内提交序号（并发落盘还原提问顺序，可空）。</param>
    /// <returns>可直接追加的 transcript 条目。</returns>
    public static List<TranscriptEntry> Build(
        IReadOnlyList<ApiMessage> snapshot,
        int startConversationCount,
        string? modelId,
        QueryId? queryId = null,
        int? turnSeq = null) {
        ArgumentNullException.ThrowIfNull(snapshot);

        var entries = new List<TranscriptEntry>();
        var conversationIndex = 0;
        foreach (var message in snapshot) {
            if (message.Role == MessageRole.System) continue;

            var isNew = conversationIndex >= startConversationCount;
            conversationIndex++;
            if (!isNew) continue;

            // 空 content 的 assistant 消息（工具调用轮次）写占位，避免恢复时丢失 assistant 轮次。
            var content = message.Content;
            if (string.IsNullOrEmpty(content) && message.Role == MessageRole.Assistant)
                content = "(tool call)";
            if (string.IsNullOrEmpty(content))
                continue;

            entries.Add(new TranscriptEntry {
                Role = message.Role.ToValue(),
                Content = content,
                Timestamp = DateTime.UtcNow,
                ModelId = modelId,
                QueryId = queryId,
                TurnSeq = turnSeq,
            });
        }
        return entries;
    }
}