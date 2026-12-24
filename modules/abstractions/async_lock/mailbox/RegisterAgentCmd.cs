namespace Core.Utils;

/// <summary>注册 Agent 邮箱，创建对应的有界 Channel。</summary>
public sealed record RegisterAgentCmd<TMessage>(AgentId AgentId, SessionId? SessionId = null) : MailboxCmd<TMessage>;
