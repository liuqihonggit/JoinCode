namespace Core.Utils;

/// <summary>注册 Agent 邮箱，创建对应的有界 Channel。</summary>
public sealed record RegisterAgentCmd<TMessage>(string AgentId, string? SessionId = null) : MailboxCmd<TMessage>;
