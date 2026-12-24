namespace Core.Utils;

/// <summary>
/// Agent 邮箱条目 — 合并 Agent 的 Channel 与 SessionId 为单一数据结构，按 agentId 索引。
/// <para>消除 <c>MailboxBase</c> 中两个并行字典（<c>_agentChannels</c> + <c>_agentSessions</c>）的同步开销与一致性风险。</para>
/// </summary>
/// <typeparam name="TMessage">消息类型</typeparam>
/// <param name="Channel">Agent 的有界消息通道。</param>
/// <param name="SessionId">可选会话 ID（跨进程邮箱用于路由），null 表示未关联会话。</param>
public sealed record AgentMailboxEntry<TMessage>(
    Channel<TMessage> Channel,
    SessionId? SessionId = null);
