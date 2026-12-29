namespace Core.Context.Compact;

/// <summary>一个 map 分块（DSG084）— 按 tool-call 组对齐，不拆 Assistant+Tool 组。</summary>
public sealed class ContextMessageChunk {
    /// <summary>块序号（从 0 开始）。</summary>
    public int Index { get; init; }
    /// <summary>原始消息起始索引（含）。</summary>
    public int StartMessageIndex { get; init; }
    /// <summary>原始消息结束索引（不含）。</summary>
    public int EndMessageIndex { get; init; }
    /// <summary>块内消息。</summary>
    public IReadOnlyList<ApiMessage> Messages { get; init; } = [];
    /// <summary>块估算 token 数。</summary>
    public int TokenCount { get; init; }
    /// <summary>是否因单个 tool-call 组超预算而独立成块（需告警）。</summary>
    public bool OversizedSingleGroup { get; init; }
}

/// <summary>
/// 会话分块器（DSG084）— 按 Assistant + 后续 Tool 为一组与 token 预算切块；
/// 单组超预算时独立成块并标记告警，绝不拆组。
/// </summary>
public sealed class SessionChunkPartitioner {
    private readonly IMicrocompactService _microcompactService;

    /// <summary>初始化分块器。</summary>
    /// <param name="microcompactService">token 估算服务。</param>
    public SessionChunkPartitioner(IMicrocompactService microcompactService) {
        _microcompactService = microcompactService ?? throw new ArgumentNullException(nameof(microcompactService));
    }

    /// <summary>把归档消息切分为 map 块。</summary>
    /// <param name="messages">待归档消息（按时间顺序）。</param>
    /// <param name="tokenBudget">单块 token 预算（小于 1 时按 1 处理）。</param>
    /// <returns>分块列表；空输入返回空列表。</returns>
    public IReadOnlyList<ContextMessageChunk> Partition(IReadOnlyList<ApiMessage> messages, int tokenBudget) {
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Count == 0) return [];
        var budget = Math.Max(1, tokenBudget);
        var groups = BuildGroups(messages);
        var chunks = new List<ContextMessageChunk>();
        var current = new List<ApiMessage>();
        var currentStart = 0;
        var currentTokens = 0;
        var currentOversized = false;

        void Flush(int endExclusive) {
            if (current.Count == 0) return;
            chunks.Add(new ContextMessageChunk {
                Index = chunks.Count,
                StartMessageIndex = currentStart,
                EndMessageIndex = endExclusive,
                Messages = [.. current],
                TokenCount = currentTokens,
                OversizedSingleGroup = currentOversized,
            });
            current.Clear();
            currentTokens = 0;
            currentOversized = false;
        }

        foreach (var group in groups) {
            var groupTokens = _microcompactService.EstimateMessageTokens(group.Messages);
            if (current.Count > 0 && currentTokens + groupTokens > budget) {
                Flush(group.StartIndex);
            }
            if (current.Count == 0) {
                currentStart = group.StartIndex;
                currentOversized = groupTokens > budget;
            }
            current.AddRange(group.Messages);
            currentTokens += groupTokens;
        }
        Flush(messages.Count);
        return chunks;
    }

    private static List<MessageGroup> BuildGroups(IReadOnlyList<ApiMessage> messages) {
        var groups = new List<MessageGroup>();
        for (var i = 0; i < messages.Count;) {
            var start = i;
            i++;
            if (messages[start].Role == MessageRole.Assistant) {
                while (i < messages.Count && messages[i].Role == MessageRole.Tool) i++;
            }
            var items = new List<ApiMessage>(i - start);
            for (var j = start; j < i; j++) items.Add(messages[j]);
            groups.Add(new MessageGroup(start, items));
        }
        return groups;
    }

    private sealed record MessageGroup(int StartIndex, IReadOnlyList<ApiMessage> Messages);
}
