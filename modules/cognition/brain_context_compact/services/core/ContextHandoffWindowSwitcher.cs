namespace Core.Context.Compact;

/// <summary>
/// 交接窗口切换器（DSG082）— 构造 replacement history：交接文档 + 最近 N 条完整消息；
/// 以 Assistant 消息及其后续连续 Tool 消息为一组，组不拆开。
/// 开关 CompactKeepFirstUserEnabled 开启时，另把压缩前最早一条用户文本消息置顶保留在新窗口；
/// 子开关 CompactKeepFirstUserSkipSummaryEnabled 控制挑选时是否跳过既往压缩摘要消息。
/// </summary>
public sealed partial class ContextHandoffWindowSwitcher : ServiceEntity, IContextHandoffWindowSwitcher {
    private readonly IMicrocompactService _microcompactService;
    private readonly ContextHandoffOptions _options;

    /// <summary>既往压缩摘要消息的元数据键（<see cref="ApiMessage.Metadata"/> 中标记为压缩摘要，子开关开启时不计入首条用户消息候选）。</summary>
    private const string CompactSummaryMetadataKey = "isCompactSummary";

    /// <summary>
    /// 初始化 <see cref="ContextHandoffWindowSwitcher"/> 实例。
    /// </summary>
    /// <param name="microcompactService">微压缩服务（token 估算）。</param>
    /// <param name="options">交接配置快照；null 时在构造期从参数目录读取。</param>
    public ContextHandoffWindowSwitcher(IMicrocompactService microcompactService, ContextHandoffOptions? options = null) {
        _microcompactService = microcompactService ?? throw new ArgumentNullException(nameof(microcompactService));
        _options = options ?? ContextHandoffOptions.FromCatalog();
    }

    /// <inheritdoc />
    public ContextHandoffWindowPlan BuildPlan(IReadOnlyList<ApiMessage> history, string handoffDocument) {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(handoffDocument);

        var conversation = history.Where(static m => m.Role != MessageRole.System).ToList();
        var groups = BuildGroups(conversation);
        var keep = Math.Max(0, _options.RecentMessagesToKeep);
        var selected = new List<IReadOnlyList<ApiMessage>>();
        var messageCount = 0;
        for (var i = groups.Count - 1; i >= 0 && messageCount < keep; i--) {
            selected.Add(groups[i]);
            messageCount += groups[i].Count;
        }
        selected.Reverse();
        var preserved = selected.SelectMany(static group => group).ToList();

        if (JccFeatureFlags.CompactKeepFirstUserEnabled) {
            var pinned = FindFirstUserMessage(conversation, JccFeatureFlags.CompactKeepFirstUserSkipSummaryEnabled);
            if (pinned is not null && !preserved.Any(item => ReferenceEquals(item, pinned))) {
                // 置顶到保留集最前：落在交接摘要之后、最近完整消息之前，不拆散任何 Assistant+Tool 组。
                preserved = [pinned, .. preserved];
            }
        }

        var archived = conversation.Where(item => !preserved.Any(preservedItem => ReferenceEquals(preservedItem, item))).ToList();

        var postTokens = _microcompactService.EstimateMessageTokens([
            new ApiMessage(MessageRole.User, handoffDocument),
            .. preserved,
        ]);

        return new ContextHandoffWindowPlan {
            ArchivedMessages = archived,
            PreservedMessages = preserved,
            PostCompactTokens = postTokens,
        };
    }

    /// <summary>
    /// 在非系统历史中定位最早的一条可保留用户文本消息：跳过空文本；是否跳过既往压缩摘要消息由子开关决定；无候选返回 null。
    /// </summary>
    /// <param name="conversation">已剔除系统消息的对话历史（按时间顺序）。</param>
    /// <param name="skipSummaryMessages">为 <see langword="true"/> 时把既往压缩摘要消息排除出候选；为 <see langword="false"/> 时摘要消息也可作为置顶候选。</param>
    /// <returns>最早的合格用户消息；不存在返回 <see langword="null"/>。</returns>
    private static ApiMessage? FindFirstUserMessage(IReadOnlyList<ApiMessage> conversation, bool skipSummaryMessages) {
        foreach (var message in conversation) {
            if (message.Role != MessageRole.User) continue;
            if (string.IsNullOrWhiteSpace(message.Content)) continue;
            if (skipSummaryMessages && IsCompactSummary(message)) continue;
            return message;
        }
        return null;
    }

    /// <summary>判断消息是否为既往压缩摘要消息（<see cref="ApiMessage.Metadata"/> 中标记 <c>isCompactSummary</c>）。</summary>
    private static bool IsCompactSummary(ApiMessage message) =>
        message.Metadata.TryGetValue(CompactSummaryMetadataKey, out var summaryMarker)
        && summaryMarker.ValueKind == JsonValueKind.True;

    private static List<IReadOnlyList<ApiMessage>> BuildGroups(IReadOnlyList<ApiMessage> messages) {
        var groups = new List<IReadOnlyList<ApiMessage>>();
        for (var i = 0; i < messages.Count;) {
            var start = i;
            i++;
            if (messages[start].Role == MessageRole.Assistant) {
                while (i < messages.Count && messages[i].Role == MessageRole.Tool) i++;
            }
            groups.Add(i - start == 1 ? [messages[start]] : messages.Skip(start).Take(i - start).ToList());
        }
        return groups;
    }
}
