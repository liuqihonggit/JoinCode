namespace Core.Context.Compact;

/// <summary>
/// 交接窗口切换器（DSG082）— 构造 replacement history：交接文档 + 最近 N 条完整消息；
/// 以 Assistant 消息及其后续连续 Tool 消息为一组，组不拆开。
/// </summary>
public sealed partial class ContextHandoffWindowSwitcher : ServiceEntity, IContextHandoffWindowSwitcher {
    private readonly IMicrocompactService _microcompactService;
    private readonly ContextHandoffOptions _options;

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
        var archived = conversation.Take(conversation.Count - preserved.Count).ToList();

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
