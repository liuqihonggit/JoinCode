namespace Core.Utils;

/// <summary>Agent 注销事件。</summary>
public sealed record AgentUnregisteredEvt<TMessage>(string AgentId) : MailboxEvt<TMessage>;
