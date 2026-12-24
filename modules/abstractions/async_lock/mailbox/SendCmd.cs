namespace Core.Utils;

/// <summary>投递消息到指定 Agent 邮箱。</summary>
public sealed record SendCmd<TMessage>(AgentId AgentId, TMessage Message) : MailboxCmd<TMessage>;
