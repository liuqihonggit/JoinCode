namespace Core.Utils;

/// <summary>广播消息到所有已注册邮箱（可排除发送者）。</summary>
public sealed record BroadcastCmd<TMessage>(TMessage Message, AgentId? ExcludeAgentId = null) : MailboxCmd<TMessage>;
