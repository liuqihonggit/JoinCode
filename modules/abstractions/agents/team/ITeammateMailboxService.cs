namespace JoinCode.Abstractions.Interfaces;

public interface ITeammateMailboxService {
    /// <summary>异步发送消息。</summary>
    ValueTask<MailboxMessage> SendAsync(MailboxSendRequest request, CancellationToken ct = default);

    /// <summary>异步读取未读消息。</summary>
    ValueTask<IReadOnlyList<MailboxMessage>> ReadUnreadAsync(AgentId agentId, SessionId sessionId, CancellationToken ct = default);

    /// <summary>异步读取自指定行索引以来的消息。</summary>
    ValueTask<IReadOnlyList<MailboxMessage>> ReadSinceAsync(AgentId agentId, SessionId sessionId, int sinceLineIndex, CancellationToken ct = default);

    /// <summary>异步标记消息为已读。</summary>
    ValueTask MarkAsReadAsync(AgentId agentId, SessionId sessionId, IEnumerable<MessageId> messageIds, CancellationToken ct = default);

    /// <summary>异步获取未读消息数。</summary>
    ValueTask<int> GetUnreadCountAsync(AgentId agentId, SessionId sessionId, CancellationToken ct = default);

    /// <summary>异步获取或创建读取游标。</summary>
    ValueTask<MailboxReadCursor> GetOrCreateCursorAsync(AgentId agentId, SessionId sessionId, CancellationToken ct = default);

    /// <summary>异步读取全部消息。</summary>
    ValueTask<IReadOnlyList<MailboxMessage>> ReadAllAsync(AgentId agentId, SessionId sessionId, CancellationToken ct = default);
}