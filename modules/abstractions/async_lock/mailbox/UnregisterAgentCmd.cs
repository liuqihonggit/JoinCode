namespace Core.Utils;

/// <summary>注销 Agent 邮箱，完成对应 Channel 并移除映射。</summary>
public sealed record UnregisterAgentCmd<TMessage>(AgentId AgentId) : MailboxCmd<TMessage>;
